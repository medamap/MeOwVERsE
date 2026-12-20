<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

use MeOwVERsE\TowerPhp\Application\Bootstrap\BootstrapService;
use MeOwVERsE\TowerPhp\Application\Front\ActorProfileService;
use MeOwVERsE\TowerPhp\Application\Front\CachedProjectionService;
use MeOwVERsE\TowerPhp\Application\Front\FrontAuthenticationService;
use MeOwVERsE\TowerPhp\Application\Front\IconUploadService;
use MeOwVERsE\TowerPhp\Application\Front\ProjectionService;
use MeOwVERsE\TowerPhp\Application\Front\UserRegistrationService;
use MeOwVERsE\TowerPhp\Domain\Bootstrap\BootstrapConfig;
use MeOwVERsE\TowerPhp\Domain\Front\ActorNamespace;
use MeOwVERsE\TowerPhp\Domain\Front\ActorProfile;
use MeOwVERsE\TowerPhp\Domain\Front\FrontIcon;
use MeOwVERsE\TowerPhp\Domain\Front\FrontResolver;
use MeOwVERsE\TowerPhp\Domain\Front\FrontTarget;
use MeOwVERsE\TowerPhp\Domain\Front\FrontUser;
use MeOwVERsE\TowerPhp\Domain\Front\Projection;
use MeOwVERsE\TowerPhp\Domain\Front\UserOperationOutcome;
use MeOwVERsE\TowerPhp\Domain\Front\UserOperator;
use MeOwVERsE\TowerPhp\Domain\Front\UserSummary;
use MeOwVERsE\TowerPhp\Domain\Repositories\ILedgerRepository;
use MeOwVERsE\TowerPhp\Domain\Repositories\IRepositoryRegistry;
use MeOwVERsE\TowerPhp\Infrastructure\Bootstrap\BootstrapConfigProvider;
use MeOwVERsE\TowerPhp\Infrastructure\Front\IconStore;
use MeOwVERsE\TowerPhp\Infrastructure\Http\HttpRequest;
use MeOwVERsE\TowerPhp\Infrastructure\Http\HttpResponse;
use MeOwVERsE\TowerPhp\Presentation\FrontRoute;

/**
 * The controller of the front of the tower (spec 9.1, spec 9.2, spec 9.3).
 *
 * The front answers two shapes of the same view:
 *
 * - the unauthenticated front is the public projection. It is cut by the visibility rules, and
 *   nothing private may appear in it. That is the hard security condition of the ticket.
 * - the authenticated front is the full view. It holds everything the repository holds.
 *
 * The two are built by the same projection service, so a private item cannot leak into the
 * unauthenticated view by a mistake in one of the two paths. The only difference between them is
 * the visibility cut.
 *
 * The controller holds no rule of the tower: the resolution of the path is the resolver's work
 * and the cut of the view is the projection service's work.
 */
final class FrontController
{
    /** The media type of the HTML answer. */
    public const HTML_CONTENT_TYPE = 'text/html; charset=utf-8';

    /** The media type of the JSON answer. */
    public const JSON_CONTENT_TYPE = 'application/json; charset=utf-8';

    /** The query parameter that asks for the JSON answer instead of the HTML one. */
    public const FORMAT_PARAMETER = 'format';

    /** The query parameter that asks for the full view, with a credential that carries it. */
    public const CREDENTIAL_PARAMETER = 'credential';

    /** The segment that asks the front to open a session of a human user. */
    public const SIGN_IN_SEGMENT = 'sign-in';

    /** The segment that shows the page of the sign in of a human user. */
    public const LOGIN_SEGMENT = 'login';

    /** The segment that closes the session of a human user. */
    public const LOGOUT_SEGMENT = 'logout';

    /** The segment that shows the page of the own account (TOWER-M2-3A). */
    public const ME_SEGMENT = 'me';

    /** The segment that opens the page of another account of the front (TOWER-M2-3A). */
    public const USERS_SEGMENT = 'users';

    /** The segment that opens the page of the administration of the front (TOWER-M2-3B). */
    public const ADMIN_SEGMENT = 'admin';

    /** The segment that names the icon of an account (TOWER-M2 design 5.7). */
    public const ICON_SEGMENT = 'icon';

    public function __construct(
        private readonly IRepositoryRegistry $repositories,
        private readonly ProjectionService|CachedProjectionService $projection,
        private readonly FrontAuthenticationService $authentication,
        private readonly FrontRenderer $renderer,
        private readonly LoginPageRenderer $loginPage = new LoginPageRenderer(),
        private readonly ?FrontOptionsResolver $options = null,
        private readonly ?BootstrapPageRenderer $bootstrapPage = null,
        private readonly ?BootstrapConfigProvider $bootstrapConfig = null,
        private readonly ?BootstrapService $bootstrap = null,
        private readonly ?UserPageRenderer $userPages = null,
        private readonly ?UserRegistrationService $users = null,
        private readonly ?AdminPageRenderer $adminPage = null,
        private readonly ?IconUploadService $icons = null,
        private readonly ?IconStore $iconStore = null,
        private readonly ?ActorProfileService $actors = null,
    ) {
    }

    /**
     * Answers a request that addresses the front.
     *
     * @param FrontRoute $route The route the request carries.
     * @param HttpRequest $request The request.
     */
    public function handle(FrontRoute $route, HttpRequest $request): HttpResponse
    {
        // The sign in is the one operation of the front. It opens a session of the human front
        // user, and it is the only place the password of a user is handled.
        if ($route->segments === [self::SIGN_IN_SEGMENT]) {
            return $this->handleSignIn($request);
        }

        // The logo of the tower is a static asset of the front. It is answered before the path is
        // resolved into a target of the tree, because it addresses no node of the tree.
        if (FrontLogo::addresses($route->segments)) {
            return $this->handleLogo($route->repository, $request);
        }

        // The icon of an account is a static asset of the front as well (TOWER-M2 design 5.4).
        // Its path has three segments below the repository, so it is told apart from the logo by
        // its shape. The icon is answered without an authentication: an icon is a face, and not a
        // secret.
        if (FrontIconAsset::addresses($route->segments)) {
            return $this->handleIcon($route->repository, $route->segments[2], $request);
        }

        // The page of the sign in and the closing of a session are the browser way of the same
        // operation. They are reserved segments of the front, so they are answered before the
        // path is resolved into a target of the tree.
        if ($route->segments === [self::LOGIN_SEGMENT]) {
            return $this->handleLogin($route, $request);
        }
        if ($route->segments === [self::LOGOUT_SEGMENT]) {
            return $this->handleLogout($route, $request);
        }

        // The screen of the initialization takes the place of the projection while the tower
        // holds no administrator (TOWER-M2 design 2.3). Every path of the repository answers
        // the screen, and the screen carries no form: the registration is done by an API call.
        //
        // The screen is asked for only when the tower really holds no administrator. The state
        // of the tower decides it, and not the configuration file: the screen never comes back
        // once an administrator was registered, not even when that administrator was deleted
        // (design 2.3 and 2.5).
        $bootstrapScreen = $this->bootstrapScreen();
        if ($bootstrapScreen !== null) {
            return $this->handleBootstrapScreen($route, $request, $bootstrapScreen);
        }

        // The page of the own account and the page of another account are the reserved segments
        // of the users of the front (TOWER-M2-3A). They are answered before the path is resolved
        // into a target of the tree, because they address a user and not a node of the tree.
        if ($route->segments === [self::ME_SEGMENT]) {
            return $this->handleMe($route, $request);
        }
        if ($route->segments === [self::ME_SEGMENT, self::ICON_SEGMENT]) {
            // The upload of the icon of the own account is the front plane of the upload
            // (TOWER-M2 design 5.7). It calls the same application entrance as the API plane.
            return $this->handleOwnIconUpload($request);
        }
        if (count($route->segments) === 2 && $route->segments[0] === self::USERS_SEGMENT) {
            return $this->handleUserPage($route, $request, $route->segments[1]);
        }

        // The page of the administration and the registration of a user are the reserved segments
        // of the administration of the front (TOWER-M2-3B). They are answered before the path is
        // resolved into a target of the tree, and the POST is answered before the GET-only check
        // below refuses it.
        if ($route->segments === [self::ADMIN_SEGMENT]) {
            return $this->handleAdminPage($route, $request);
        }
        if (count($route->segments) === 2
            && $route->segments[0] === self::ADMIN_SEGMENT
            && $route->segments[1] === self::USERS_SEGMENT) {
            return $this->handleAdminUsers($route, $request);
        }

        if ($request->method !== 'GET') {
            return HttpResponse::error(405, 'method_not_allowed', 'The front is a GET request.');
        }

        $repository = $this->repositories->open($route->repository);
        $tree = $repository->domainTree();

        $target = FrontResolver::resolve(
            $route->repository,
            $route->segments,
            $tree,
            fn (string $domainId): array => $repository->milestoneSlugsOf($domainId),
            fn (int $number): array => $repository->ticketsWithNumber($number),
            fn (int $number): array => $repository->unassignedTicketsWithNumber($number),
        );
        if ($target === null) {
            return HttpResponse::error(404, 'not_found', 'The path addresses nothing in the tower.');
        }

        // The credential of the request decides whether the answer is the public projection or
        // the full view. An absent credential is the public projection, and the public projection
        // is the safe side: the default is private (spec 9.3).
        //
        // The completeness of a projection is a property of the rules and of the level of every
        // node, not of the credential alone: a view that withholds something is not complete.
        // The authenticated projection is the full view: it holds every node of the repository.
        $user = $this->authentication->authenticate($this->credentialOf($request));
        $authenticated = $user !== null;

        // The projection is asked of the projection service, which may read it out of the cache
        // (TOWER-10-FRONT-CACHE). The identity of the viewer travels with the request, because the
        // disclosure level of the projection depends on it: the anonymous viewer never sees more
        // than `summary_open`, and an authenticated viewer sees every node at its own level.
        $projection = $this->projectionOf($repository, $target, $authenticated, $user);
        if ($projection === null) {
            // The target addresses a node the rules do not publish, or the combination of the
            // sigils contradicts itself. The front answers a 404 and not a 403, so that it never
            // tells that the node exists.
            return HttpResponse::error(404, 'not_found', 'The path addresses nothing in the tower.');
        }
        $complete = $projection->complete;

        if ($this->wantsJson($request)) {
            // The JSON answer is the answer of the protocol: the display options touch the HTML
            // document only, and they are ignored here.
            return new HttpResponse(
                200,
                $projection->toWire(),
                [
                    'Content-Type' => self::JSON_CONTENT_TYPE,
                    'X-Tower-Front-View' => $complete ? 'full' : 'public',
                    'X-Tower-Front-Provider' => $this->authentication->providerName(),
                    'X-Tower-Front-Renderer' => $this->renderer->name(),
                ],
            );
        }

        $resolution = $this->resolveOptions($request);
        $context = new FrontRenderContext(
            $resolution->options,
            $resolution->consent,
            $request->path,
            true,
            $user === null ? null : FrontViewer::of($user),
        );

        return new HttpResponse(
            200,
            ['html' => $this->renderer->render($projection->toWire(), $this->titleOf($projection->toWire()), $context)],
            [
                'Content-Type' => self::HTML_CONTENT_TYPE,
                'X-Tower-Front-View' => $complete ? 'full' : 'public',
                'X-Tower-Front-Provider' => $this->authentication->providerName(),
                'X-Tower-Front-Renderer' => $this->renderer->name(),
                'X-Tower-Front-Theme' => $resolution->options->theme,
                'X-Tower-Front-Font-Step' => (string) $resolution->options->fontStep,
                'X-Tower-Front-Refresh' => $resolution->options->refresh,
            ],
            $resolution->cookies,
        );
    }

    /**
     * The projection of a target, for a viewer.
     *
     * The projection service of the front may be the cached one (TOWER-10-FRONT-CACHE): the
     * projection is a pure function of the content of the ledger, of the target and of the
     * identity of the viewer, so it may be read out of the cache while the head watermark of the
     * repository does not move.
     *
     * The identity of the viewer travels with the request as the key of the cache, because every
     * input that decides the disclosure level of the projection belongs to the key: the
     * authentication itself, the identity of the user, and the domains the user is responsible for
     * (TOWER-M2 design 3.4). A projection of a level may never be handed to a viewer of another
     * level: to give the full view to an anonymous visitor would be an accident.
     *
     * @param ILedgerRepository $repository The repository the target is in.
     * @param FrontTarget $target The target the projection is built for.
     * @param bool $authenticated Whether the viewer is authenticated.
     * @param FrontUser|null $user The identity of the viewer, when it has one.
     */
    private function projectionOf(
        ILedgerRepository $repository,
        FrontTarget $target,
        bool $authenticated,
        ?FrontUser $user,
    ): ?Projection {
        // The stage of the account caps the view of the viewer (TOWER-11-DISCLOSURE-STAGES). It
        // travels with the request, because the stage is one of the inputs that decide the
        // disclosure level of the projection.
        //
        // The roles of the administrators are outside the stages: the boss and the top audit see
        // the node at its own level, whatever the stage of the account says. The cap of the stage
        // of such an account is null, and a null cap caps nothing (design 3.2).
        $stage = $user === null
            ? null
            : FrontUser::stageCapOf($user->role, $user->stage);
        if ($this->projection instanceof CachedProjectionService) {
            return $this->projection->project(
                $repository,
                $target,
                $authenticated,
                $this->viewerKey($user),
                $stage,
            );
        }
        return $this->projection->project($repository, $target, $authenticated, $stage);
    }

    /**
     * The key of the viewer, as the disclosure level of the projection depends on it.
     *
     * The key of the anonymous viewer is empty: the anonymous viewer sees the public projection,
     * and the public projection is the same for every anonymous visitor.
     *
     * The stage of the account is part of the key (TOWER-11-DISCLOSURE-STAGES design 6.4): the
     * stage decides how much of the node the viewer sees, and a projection of the stage 3 may
     * never be handed to a viewer of the stage 1. The stage of an administrator is null, and it
     * is part of the key as an empty string, so that the boss and a stage 1 account never share a
     * cache entry.
     *
     * @param FrontUser|null $user The identity of the viewer, when it has one.
     */
    private function viewerKey(?FrontUser $user): string
    {
        if ($user === null) {
            return '';
        }
        $domains = $user->domainIds;
        sort($domains);
        return $user->userId . "\0" . $user->role . "\0" . implode(',', $domains)
            . "\0" . ($user->stage ?? '');
    }

    /**
     * The configuration of the bootstrap, when the tower is wired for the initialization.
     *
     * The value is null when the tower holds no service of the bootstrap at all, and then the
     * front shows the projection as it always did.
     *
     * The screen of the initialization is shown while the tower holds no administrator. It is
     * shown never again once an administrator was registered: the state of the tower remembers
     * that an administrator was there, even after that administrator was deleted (design 2.3
     * and 2.5). A tower that was seeded with an administrator never shows the screen at all.
     */
    private function bootstrapScreen(): ?BootstrapConfig
    {
        if ($this->bootstrapPage === null || $this->bootstrapConfig === null || $this->bootstrap === null) {
            return null;
        }
        // An administrator was registered already: the screen of the initialization is over and
        // it never comes back (design 2.3 and 2.5).
        if ($this->bootstrap->administratorRegistered()) {
            return null;
        }
        // An administrator is in the tower right now: the tower is not uninitialized, so the
        // screen of the initialization is not its page (design 2.3).
        if ($this->bootstrap->administratorExists()) {
            return null;
        }
        return $this->bootstrapConfig->config();
    }

    /**
     * Answers the screen of the initialization of the tower (TOWER-M2 design 2.3 and 2.4).
     *
     * The guidance screen is shown when the configuration file exists and is enabled. The
     * uninitialized screen is shown when it is missing or turned off: the steps of the guidance
     * screen do not hold then, so another screen says which part is missing (design 2.4).
     *
     * A request that asks for the JSON form of the front gets the JSON form of the
     * initialization, so that the convention of the front holds on every path (design 7.1). The
     * document carries the state of the initialization and nothing else: no path of the
     * configuration file, no part of its content, and no name of a user (design 8.4).
     *
     * @param FrontRoute $route The route the request carries.
     * @param HttpRequest $request The request.
     * @param BootstrapConfig $config The configuration of the bootstrap.
     */
    private function handleBootstrapScreen(
        FrontRoute $route,
        HttpRequest $request,
        BootstrapConfig $config,
    ): HttpResponse {
        if ($request->method !== 'GET') {
            return HttpResponse::error(405, 'method_not_allowed', 'The front is a GET request.');
        }

        $resolution = $this->resolveOptions($request);
        $context = new FrontRenderContext(
            $resolution->options,
            $resolution->consent,
            $request->path,
            false,
        );

        if ($this->wantsJson($request)) {
            return new HttpResponse(
                200,
                [
                    'status' => 'ok',
                    'repository' => $route->repositoryFullName(),
                    'initialized' => false,
                    'bootstrap_available' => $config->holdsCredential(),
                    'administrator_registered' => false,
                    'guidance' => [
                        'steps' => BootstrapPageRenderer::STEPS,
                        'endpoint' => '/' . $route->repositoryFullName() . '/api/v1/bootstrap/register',
                        'status_endpoint' => '/' . $route->repositoryFullName() . '/api/v1/bootstrap/status',
                    ],
                    'notice' => BootstrapPageRenderer::NOTICE,
                ],
                [
                    'Content-Type' => self::JSON_CONTENT_TYPE,
                    'X-Tower-Front-Renderer' => BootstrapPageRenderer::NAME,
                ],
            );
        }

        $html = $config->holdsCredential()
            ? $this->bootstrapPage->renderGuidance($route->repository, $context)
            : $this->bootstrapPage->renderUninitialized($route->repository, $config, $context);

        return new HttpResponse(
            200,
            ['html' => $html],
            [
                'Content-Type' => self::HTML_CONTENT_TYPE,
                'X-Tower-Front-Renderer' => BootstrapPageRenderer::NAME,
                'X-Tower-Front-Theme' => $resolution->options->theme,
                'X-Tower-Front-Font-Step' => (string) $resolution->options->fontStep,
                'X-Tower-Front-Refresh' => $resolution->options->refresh,
            ],
            $resolution->cookies,
        );
    }

    /**
     * Answers the page of the own account.
     *
     * The page shows the account that the session belongs to (TOWER-M2-3A). The screen is
     * reserved for a signed in user: without a credential the page is not answered, and an
     * absent credential is not a state that carries the page of an account.
     *
     * @param FrontRoute $route The route the request carries.
     * @param HttpRequest $request The request.
     */
    private function handleMe(FrontRoute $route, HttpRequest $request): HttpResponse
    {
        $missing = $this->userScreensMissing();
        if ($missing !== null) {
            return $missing;
        }

        // The repository is looked up with find(), and not with open(): open() would create the
        // repository on the spot, and the page of an account must not create a repository.
        if ($this->repositories->find($route->repository) === null) {
            return HttpResponse::error(404, 'not_found', 'The tower holds no such repository.');
        }

        $user = $this->authentication->authenticate($this->credentialOf($request));
        if ($user === null) {
            return HttpResponse::error(401, 'unauthenticated', 'The page of an account needs a session.');
        }

        $ownName = FrontViewer::of($user)->userName;
        $outcome = $this->users->detail(UserOperator::ofUser($user), $ownName);
        if (!$outcome->succeeded() || $outcome->user === null) {
            return HttpResponse::error($outcome->status(), $outcome->reason, $outcome->detail);
        }

        $actors = $this->actorsOf($route, [$user->userId]);

        return $this->renderUserPage($route, $request, $outcome->user, $actors);
    }

    /**
     * Answers the page of another account of the front.
     *
     * The page of another account is the privilege of an administrator (TOWER-M2-3A). The
     * refusal of a plain user is answered before the account is looked up, so that the existence
     * of an account is not revealed to a caller without the privilege.
     *
     * @param FrontRoute $route The route the request carries.
     * @param HttpRequest $request The request.
     * @param string $name The name of the account the page is about.
     */
    private function handleUserPage(FrontRoute $route, HttpRequest $request, string $name): HttpResponse
    {
        $missing = $this->userScreensMissing();
        if ($missing !== null) {
            return $missing;
        }

        if ($this->repositories->find($route->repository) === null) {
            return HttpResponse::error(404, 'not_found', 'The tower holds no such repository.');
        }

        $user = $this->authentication->authenticate($this->credentialOf($request));
        if ($user === null) {
            return HttpResponse::error(401, 'unauthenticated', 'The page of an account needs a session.');
        }

        if (!$user->isAdministrator()) {
            return HttpResponse::error(
                403,
                'permission_denied',
                'Only an administrator may open the page of another account.',
            );
        }

        $outcome = $this->users->detail(UserOperator::ofUser($user), $name);
        if (!$outcome->succeeded() || $outcome->user === null) {
            return HttpResponse::error($outcome->status(), $outcome->reason, $outcome->detail);
        }

        $actors = $this->actorsOf($route, [$outcome->user->userId]);

        return $this->renderUserPage($route, $request, $outcome->user, $actors);
    }

    /**
     * Answers the page of the administration of the front.
     *
     * The page is the privilege of the boss (TOWER-M2-3B). The refusal of a plain user is
     * answered before the list of the users is read, so that no account is revealed to a caller
     * without the privilege.
     *
     * @param FrontRoute $route The route the request carries.
     * @param HttpRequest $request The request.
     */
    private function handleAdminPage(FrontRoute $route, HttpRequest $request): HttpResponse
    {
        $missing = $this->adminScreenMissing();
        if ($missing !== null) {
            return $missing;
        }

        if ($this->repositories->find($route->repository) === null) {
            return HttpResponse::error(404, 'not_found', 'The tower holds no such repository.');
        }

        $user = $this->authentication->authenticate($this->credentialOf($request));
        if ($user === null) {
            return HttpResponse::error(401, 'unauthenticated', 'The page of the administration needs a session.');
        }

        if (!$user->isAdministrator()) {
            return HttpResponse::error(
                403,
                'permission_denied',
                'Only a boss may open the page of the administration.',
            );
        }

        if ($request->method !== 'GET') {
            return HttpResponse::error(405, 'method_not_allowed', 'The page of the administration is a GET request.');
        }

        $outcome = $this->users->list(UserOperator::ofUser($user));
        if (!$outcome->succeeded()) {
            return HttpResponse::error($outcome->status(), $outcome->reason, $outcome->detail);
        }

        $actors = $this->actorsOf($route, self::userIdsOf($outcome->users));

        return $this->renderAdminPage($route, $request, $outcome->users, $actors, null);
    }

    /**
     * Answers the registration of a user from the administration page.
     *
     * The registration goes through the same application entry as the POST of the API
     * (TOWER-M2-3B): the same service, the same request keys. On success the browser is sent back
     * to the page of the administration; on failure the form is answered again with the error, and
     * the tower does not crash.
     *
     * @param FrontRoute $route The route the request carries.
     * @param HttpRequest $request The request.
     */
    private function handleAdminUsers(FrontRoute $route, HttpRequest $request): HttpResponse
    {
        $missing = $this->adminScreenMissing();
        if ($missing !== null) {
            return $missing;
        }

        if ($this->repositories->find($route->repository) === null) {
            return HttpResponse::error(404, 'not_found', 'The tower holds no such repository.');
        }

        $user = $this->authentication->authenticate($this->credentialOf($request));
        if ($user === null) {
            return HttpResponse::error(401, 'unauthenticated', 'The registration needs a session.');
        }

        if (!$user->isAdministrator()) {
            return HttpResponse::error(
                403,
                'permission_denied',
                'Only a boss may register a user.',
            );
        }

        if ($request->method !== 'POST') {
            return HttpResponse::error(405, 'method_not_allowed', 'The registration is a POST request.');
        }

        $fields = $request->formBody() ?? [];
        $outcome = $this->users->register(UserOperator::ofUser($user), $fields);

        if ($outcome->succeeded()) {
            return HttpResponse::redirect(
                '/' . $route->repositoryFullName() . '/' . self::ADMIN_SEGMENT,
                ['Content-Type' => self::HTML_CONTENT_TYPE],
            );
        }

        // The form is answered again with the error of the registration. The list of the users is
        // read once more so that the page holds the accounts of the moment.
        $list = $this->users->list(UserOperator::ofUser($user));
        $users = $list->succeeded() ? $list->users : [];

        $actors = $this->actorsOf($route, self::userIdsOf($users));

        return $this->renderAdminPage($route, $request, $users, $actors, $outcome->detail !== '' ? $outcome->detail : $outcome->reason);
    }

    /**
     * The answer when the screen of the administration is not wired into the controller.
     *
     * The screen is an optional dependency of the controller: a wiring that holds no screen
     * answers the page with the same absence as an unknown path.
     */
    private function adminScreenMissing(): ?HttpResponse
    {
        if ($this->users === null || $this->adminPage === null) {
            return HttpResponse::error(404, 'not_found', 'The tower holds no page of the administration.');
        }
        return null;
    }

    /**
     * The actors of the accounts a page lists (TOWER-M2-4D).
     *
     * The actors are read through the same application entry as the machine plane (design 5.5):
     * the list of each account is taken from the ledger of the repository the page belongs to.
     * The repository is looked up with find(), and not with open(): a page never creates a
     * repository. The list is empty when the actors are not wired or the account holds none.
     *
     * @param FrontRoute $route The route the request carries.
     * @param array<int, string> $userIds The identities of the accounts the page is about.
     *
     * @return array<int, ActorProfile>
     */
    private function actorsOf(FrontRoute $route, array $userIds): array
    {
        if ($this->actors === null) {
            return [];
        }

        $descriptor = $this->repositories->find($route->repository);
        if ($descriptor === null) {
            return [];
        }

        $repository = $this->repositories->open($descriptor->name);

        $actors = [];
        foreach ($userIds as $userId) {
            $namespace = ActorNamespace::ofUser($userId);
            if ($namespace === '') {
                continue;
            }
            foreach ($this->actors->profilesOf($repository, $namespace) as $actor) {
                $actors[] = $actor;
            }
        }
        return $actors;
    }

    /**
     * The identities of the users a list holds.
     *
     * @param array<int, UserSummary> $users
     *
     * @return array<int, string>
     */
    private static function userIdsOf(array $users): array
    {
        $userIds = [];
        foreach ($users as $user) {
            $userIds[] = $user->userId;
        }
        return $userIds;
    }

    /**
     * Renders the page of the administration and answers it.
     *
     * The page carries the display options of the visitor in the same way as the other screens of
     * the front (TOWER-M2-3B).
     *
     * @param FrontRoute $route The route the request carries.
     * @param HttpRequest $request The request.
     * @param array<int, UserSummary> $users The users of the tower the list shows.
     * @param array<int, ActorProfile> $actors The actors of the users the section shows.
     * @param string|null $error The error of a failed registration, when the form is answered
     *                           again.
     */
    private function renderAdminPage(FrontRoute $route, HttpRequest $request, array $users, array $actors, ?string $error): HttpResponse
    {
        $resolution = $this->resolveOptions($request);
        $context = new FrontRenderContext(
            $resolution->options,
            $resolution->consent,
            $request->path,
            false,
        );

        $html = $this->adminPage->render($route->repository, $users, $actors, $error, $context);

        return new HttpResponse(
            200,
            ['html' => $html],
            [
                'Content-Type' => self::HTML_CONTENT_TYPE,
                'X-Tower-Front-Renderer' => AdminPageRenderer::NAME,
                'X-Tower-Front-Theme' => $resolution->options->theme,
                'X-Tower-Front-Font-Step' => (string) $resolution->options->fontStep,
                'X-Tower-Front-Refresh' => $resolution->options->refresh,
            ],
            $resolution->cookies,
        );
    }

    /**
     * The answer when the screens of the users are not wired into the controller.
     *
     * The screens are optional dependencies of the controller: a wiring that holds no screen
     * answers the page with the same absence as an unknown path.
     */
    private function userScreensMissing(): ?HttpResponse
    {
        if ($this->users === null || $this->userPages === null) {
            return HttpResponse::error(404, 'not_found', 'The tower holds no page of a user.');
        }
        return null;
    }

    /**
     * Renders the page of a user and answers it.
     *
     * The page carries the display options of the visitor in the same way as the other screens
     * of the front (TOWER-M2-3A).
     *
     * @param FrontRoute $route The route the request carries.
     * @param HttpRequest $request The request.
     * @param UserSummary $user The summary of the account the page shows.
     * @param array<int, ActorProfile> $actors The actors of the account the section shows.
     */
    private function renderUserPage(FrontRoute $route, HttpRequest $request, UserSummary $user, array $actors): HttpResponse
    {
        $resolution = $this->resolveOptions($request);
        $context = new FrontRenderContext(
            $resolution->options,
            $resolution->consent,
            $request->path,
            false,
        );

        $html = $this->userPages->render($route->repository, $user, $actors, $context);

        return new HttpResponse(
            200,
            ['html' => $html],
            [
                'Content-Type' => self::HTML_CONTENT_TYPE,
                'X-Tower-Front-Renderer' => UserPageRenderer::NAME,
                'X-Tower-Front-Theme' => $resolution->options->theme,
                'X-Tower-Front-Font-Step' => (string) $resolution->options->fontStep,
                'X-Tower-Front-Refresh' => $resolution->options->refresh,
            ],
            $resolution->cookies,
        );
    }

    /**
     * Answers the request of the logo of the tower.
     *
     * The logo is a static asset of the tower. It is answered with its own media type and with a
     * long cache lifetime, because the artwork hardly ever changes.
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     * @param HttpRequest $request The request.
     */
    private function handleLogo(string $repository, HttpRequest $request): HttpResponse
    {
        if ($request->method !== 'GET') {
            return HttpResponse::error(405, 'method_not_allowed', 'The logo is a GET request.');
        }

        $bytes = self::logoBytes();
        if ($bytes === null) {
            return HttpResponse::error(404, 'not_found', 'The tower holds no logo.');
        }

        return HttpResponse::binary(200, $bytes, [
            'Content-Type' => FrontLogo::CONTENT_TYPE,
            'Content-Length' => (string) strlen($bytes),
            'Cache-Control' => 'public, max-age=' . FrontLogo::MAX_AGE . ', immutable',
        ]);
    }

    /**
     * The bytes of the logo of the tower.
     *
     * The artwork is an asset of the tower, and it is read out of the assets directory next to
     * the source of the tower.
     */
    private static function logoBytes(): ?string
    {
        $path = dirname(__DIR__, 2) . DIRECTORY_SEPARATOR . 'assets'
            . DIRECTORY_SEPARATOR . 'meowverse-logo.png';
        if (!is_file($path)) {
            return null;
        }
        $bytes = @file_get_contents($path);
        return $bytes === false ? null : $bytes;
    }

    /**
     * Answers the request of an icon of the front (TOWER-M2 design 5.4).
     *
     * The icon is answered without an authentication: an icon is a face, and not a secret. The
     * identification of the icon is checked before the file is opened, so that a path is never
     * guessed from an arbitrary text, and an icon the tower does not hold is a 404.
     *
     * The answer carries the bytes of the icon as they are, with the media type of the format
     * they are in, with a cache of one day (an icon may be changed, so it is not immutable) and
     * with an ETag that is the SHA-256 of the bytes.
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     * @param string $iconId The identification of the icon.
     * @param HttpRequest $request The request.
     */
    private function handleIcon(string $repository, string $iconId, HttpRequest $request): HttpResponse
    {
        if ($request->method !== 'GET') {
            return HttpResponse::error(405, 'method_not_allowed', 'The icon is a GET request.');
        }
        if ($this->iconStore === null) {
            return HttpResponse::error(404, 'not_found', 'The tower holds no icon.');
        }
        // The shape of the identification is checked before the file is opened, so that a path is
        // never guessed (design 5.4).
        if (!FrontIcon::isValidId($iconId)) {
            return HttpResponse::error(404, 'not_found', 'The tower holds no such icon.');
        }
        $icon = $this->iconStore->read($iconId);
        if ($icon === null) {
            return HttpResponse::error(404, 'not_found', 'The tower holds no such icon.');
        }

        return HttpResponse::binary(200, $icon['bytes'], [
            'Content-Type' => $icon['contentType'],
            'Content-Length' => (string) strlen($icon['bytes']),
            'Cache-Control' => 'public, max-age=' . FrontIconAsset::MAX_AGE,
            'ETag' => '"' . hash('sha256', $icon['bytes']) . '"',
        ]);
    }

    /**
     * Answers the upload of the icon of the own account (TOWER-M2 design 5.7).
     *
     * The upload of the front plane calls the same application entrance as the upload of the API
     * plane, so that the rules of the icon live in one place (design 5.7).
     *
     * @param HttpRequest $request The request.
     */
    private function handleOwnIconUpload(HttpRequest $request): HttpResponse
    {
        if ($this->icons === null) {
            return HttpResponse::error(404, 'not_found', 'The operation is not known.');
        }
        if ($request->method !== 'POST') {
            return HttpResponse::error(405, 'method_not_allowed', 'The upload of an icon is a POST request.');
        }

        $user = $this->authentication->authenticate($this->credentialOf($request));
        if ($user === null) {
            return HttpResponse::error(
                401,
                'unauthorized',
                'The upload of an icon needs a session.',
            );
        }

        $bytes = $this->iconBytesOf($request);
        if ($bytes === null) {
            return HttpResponse::error(
                400,
                IconUploadService::REASON_INVALID_ICON,
                'The upload carries one file in the field "' . IconUploadService::FIELD_NAME . '".',
            );
        }

        $ownName = FrontViewer::of($user)->userName;
        $outcome = $this->icons->upload(UserOperator::ofUser($user), $ownName, $bytes);
        if (!$outcome->succeeded()) {
            return HttpResponse::error($outcome->status(), $outcome->reason, $outcome->detail);
        }

        return HttpResponse::ok([
            'status' => 'ok',
            'icon_id' => $outcome->iconId,
        ]);
    }

    /**
     * The bytes of the icon a multipart request carries, or null when it carries none.
     *
     * The field of the file is the one the design names (design 5.7), and the bytes themselves are
     * looked at by the service: the name of the file the sender sent says nothing about the
     * format of the image.
     *
     * @param HttpRequest $request The request.
     */
    private function iconBytesOf(HttpRequest $request): ?string
    {
        $files = $request->files();
        $file = $files[IconUploadService::FIELD_NAME] ?? null;
        if ($file === null) {
            return null;
        }
        return $file->bytes();
    }

    /**
     * Resolves the display options of a request.
     *
     * @param HttpRequest $request The request.
     */
    private function resolveOptions(HttpRequest $request): FrontResolution
    {
        if ($this->options === null) {
            return new FrontResolution(
                FrontOptions::defaults(),
                FrontOptionsCookie::CONSENT_UNKNOWN,
                [],
            );
        }
        return $this->options->resolve($request);
    }

    /**
     * Answers the sign in at the root of the tower.
     *
     * The path /login carries no repository, so it is answered before the repository of a path is
     * resolved. When the tower holds exactly one repository, the answer is a redirect to the
     * page of the sign in of that repository. When it holds several, the answer is a page that
     * lists them.
     *
     * @param HttpRequest $request The request.
     */
    public function handleRootLogin(HttpRequest $request): HttpResponse
    {
        if ($request->method !== 'GET') {
            return HttpResponse::error(405, 'method_not_allowed', 'The sign in is a GET request.');
        }

        $names = [];
        foreach ($this->repositories->all() as $descriptor) {
            $names[] = $descriptor->name;
        }
        sort($names);

        if (count($names) === 1) {
            return HttpResponse::redirect('/' . $names[0] . '.mewmew' . '/' . self::LOGIN_SEGMENT, [
                'Content-Type' => self::HTML_CONTENT_TYPE,
            ]);
        }
        if ($names === []) {
            return HttpResponse::error(404, 'not_found', 'The tower holds no repository yet.');
        }

        $resolution = $this->resolveOptions($request);
        $context = new FrontRenderContext(
            $resolution->options,
            $resolution->consent,
            $request->path,
            false,
        );

        return new HttpResponse(
            200,
            ['html' => $this->loginPage->renderPicker($names, $context)],
            [
                'Content-Type' => self::HTML_CONTENT_TYPE,
                'X-Tower-Front-Renderer' => LoginPageRenderer::NAME,
                'X-Tower-Front-Theme' => $resolution->options->theme,
                'X-Tower-Front-Font-Step' => (string) $resolution->options->fontStep,
                'X-Tower-Front-Refresh' => $resolution->options->refresh,
            ],
            $resolution->cookies,
        );
    }

    /**
     * The sign in of a human front user (spec 5.5).
     *
     * The answer is the token of the session. The front keeps it and presents it in the
     * authorization header afterwards.
     *
     * The sign in belongs to the provider, so the controller asks the provider. A provider that
     * delegates to an identity provider of a company answers with a redirect instead, and the
     * front follows it.
     */
    private function handleSignIn(HttpRequest $request): HttpResponse
    {
        if ($request->method !== 'POST') {
            return HttpResponse::error(405, 'method_not_allowed', 'The sign in is a POST request.');
        }
        $body = $request->jsonBody() ?? [];
        $userName = isset($body['user_name']) && is_string($body['user_name']) ? $body['user_name'] : '';
        $password = isset($body['password']) && is_string($body['password']) ? $body['password'] : '';

        $outcome = $this->authentication->signIn($userName, $password);
        if ($outcome === null) {
            return HttpResponse::error(401, 'unauthorized', 'The user name or the password is wrong.');
        }
        if ($outcome->hasRedirect()) {
            return HttpResponse::ok([
                'redirect_to' => $outcome->redirectTo,
                'provider' => $this->authentication->providerName(),
            ]);
        }
        if (!$outcome->hasSession()) {
            return HttpResponse::error(
                501,
                'not_implemented',
                'The authentication provider in charge does not open a session here.',
            );
        }
        return HttpResponse::ok([
            'token' => $outcome->token,
            'provider' => $this->authentication->providerName(),
        ]);
    }

    /**
     * The page of the sign in of a human front user, and the sign in itself.
     *
     * A GET answers the page with the form. A POST answers the sign in: the credential check
     * belongs to the authentication service of the front, so the controller only asks it.
     *
     * On success the answer is a redirect to the top of the repository, and the token of the
     * session travels in the cookie of the session. On failure the page is answered again, with
     * a generic error and without a cookie.
     *
     * @param FrontRoute $route The route the request carries.
     * @param HttpRequest $request The request.
     */
    private function handleLogin(FrontRoute $route, HttpRequest $request): HttpResponse
    {
        if ($request->method === 'GET') {
            return $this->loginPageResponse($route->repository, 200, false, $request);
        }
        if ($request->method !== 'POST') {
            return HttpResponse::error(405, 'method_not_allowed', 'The sign in is a POST request.');
        }

        $fields = $request->formBody() ?? [];
        $userName = $fields['user_name'] ?? '';
        $password = $fields['password'] ?? '';

        $outcome = $this->authentication->signIn($userName, $password);
        if ($outcome === null || !$outcome->hasSession() || $outcome->token === null) {
            // The message is the same for a missing user name and for a wrong password, so that
            // the page does not tell which of the two was wrong.
            return $this->loginPageResponse($route->repository, 401, true, $request);
        }
        if ($outcome->hasRedirect()) {
            // A provider that delegates to an identity provider of a company sends the browser
            // there, and the session comes back as a cookie of that provider.
            return HttpResponse::redirect((string) $outcome->redirectTo, [
                'Content-Type' => self::HTML_CONTENT_TYPE,
            ]);
        }

        return HttpResponse::redirect('/' . $route->repositoryFullName(), [
            'Set-Cookie' => FrontSessionCookie::open($outcome->token, $this->isSecure($request)),
            'Content-Type' => self::HTML_CONTENT_TYPE,
        ]);
    }

    /**
     * The closing of the session of a human front user.
     *
     * The cookie of the session is expired, and the browser is sent back to the top of the
     * repository. The token of the session itself belongs to the authentication provider, and
     * the provider of this tower cannot revoke it: the store of the local accounts holds the
     * sessions until they expire.
     *
     * @param FrontRoute $route The route the request carries.
     * @param HttpRequest $request The request.
     */
    private function handleLogout(FrontRoute $route, HttpRequest $request): HttpResponse
    {
        if ($request->method !== 'GET') {
            return HttpResponse::error(405, 'method_not_allowed', 'The sign out is a GET request.');
        }
        return HttpResponse::redirect('/' . $route->repositoryFullName(), [
            'Set-Cookie' => FrontSessionCookie::clear($this->isSecure($request)),
            'Content-Type' => self::HTML_CONTENT_TYPE,
        ]);
    }

    /**
     * The answer of the page of the sign in.
     *
     * @param string $repository The name of the repository, without the .mewmew suffix.
     * @param int $status The status of the answer.
     * @param bool $failed Whether the last attempt failed.
     * @param HttpRequest|null $request The request, when the answer carries the options.
     */
    private function loginPageResponse(string $repository, int $status, bool $failed, ?HttpRequest $request = null): HttpResponse
    {
        $resolution = $request === null
            ? new FrontResolution(FrontOptions::defaults(), FrontOptionsCookie::CONSENT_UNKNOWN, [])
            : $this->resolveOptions($request);

        // The page of the sign in is the page of an anonymous visitor, but a visitor who is
        // already signed in may reach it anyway. The header of the page is drawn from the
        // credential of the request, so that the header never shows a stale state.
        $user = $request === null
            ? null
            : $this->authentication->authenticate($this->credentialOf($request));

        $context = new FrontRenderContext(
            $resolution->options,
            $resolution->consent,
            $request === null ? '/' . $repository . '.mewmew/login' : $request->path,
            false,
            $user === null ? null : FrontViewer::of($user),
        );

        return new HttpResponse(
            $status,
            ['html' => $this->loginPage->render($repository, $failed, $context)],
            [
                'Content-Type' => self::HTML_CONTENT_TYPE,
                'X-Tower-Front-Renderer' => LoginPageRenderer::NAME,
                'X-Tower-Front-Theme' => $resolution->options->theme,
                'X-Tower-Front-Font-Step' => (string) $resolution->options->fontStep,
                'X-Tower-Front-Refresh' => $resolution->options->refresh,
            ],
            $resolution->cookies,
        );
    }

    /**
     * Whether the request came in over HTTPS.
     *
     * The cookie of the session is marked Secure only when the request itself was secure, so
     * that the tower works behind a plain HTTP proxy in a local run and does not hand the token
     * of a session over an encrypted connection that the request did not use.
     *
     * @param HttpRequest $request The request.
     */
    private function isSecure(HttpRequest $request): bool
    {
        $forwarded = $request->headers['x-forwarded-proto'] ?? '';
        if (is_string($forwarded) && strtolower(trim(explode(',', $forwarded)[0])) === 'https') {
            return true;
        }
        return ($request->headers['https'] ?? '') === 'on';
    }

    /**
     * The credential of the request.
     *
     * The credential travels in the query of the request, because the front of this ticket is a
     * read only view and the answer is a document: a browser cannot send a header of its own.
     * The form the credential takes belongs to the authentication provider, not to the tower.
     *
     * The browser of a human presents its credential in the cookie of the session. The cookie is
     * read only when no authorization header is present, so that the header keeps its precedence:
     * an API client that presents a header is never overruled by a cookie of the browser.
     */
    private function credentialOf(HttpRequest $request): ?string
    {
        $credential = $request->query[self::CREDENTIAL_PARAMETER] ?? null;
        if (is_string($credential) && $credential !== '') {
            return $credential;
        }
        $bearer = $request->bearer();
        if ($bearer !== null && $bearer !== '') {
            return $bearer;
        }
        $cookie = $request->cookie(FrontSessionCookie::NAME);
        if ($cookie !== null && $cookie !== '') {
            return $cookie;
        }
        return null;
    }

    /**
     * Whether the request asks for the JSON answer.
     */
    private function wantsJson(HttpRequest $request): bool
    {
        $format = $request->query[self::FORMAT_PARAMETER] ?? '';
        return is_string($format) && strtolower($format) === 'json';
    }

    /**
     * The title of the document.
     *
     * @param array<string, mixed> $projection The wire form of the projection.
     */
    private function titleOf(array $projection): string
    {
        $repository = (string) ($projection['repository'] ?? '');
        $target = is_array($projection['target'] ?? null) ? $projection['target'] : [];
        $path = (string) ($target['path'] ?? '');
        if ($path === '') {
            return $repository . '.mewmew';
        }
        return $repository . '.mewmew / ' . $path;
    }}
