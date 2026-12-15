<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

use MeOwVERsE\TowerPhp\Application\Front\FrontAuthenticationService;
use MeOwVERsE\TowerPhp\Application\Front\ProjectionService;
use MeOwVERsE\TowerPhp\Domain\Front\FrontResolver;
use MeOwVERsE\TowerPhp\Domain\Front\FrontTarget;
use MeOwVERsE\TowerPhp\Domain\Front\FrontUser;
use MeOwVERsE\TowerPhp\Domain\Repositories\IRepositoryRegistry;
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

    public function __construct(
        private readonly IRepositoryRegistry $repositories,
        private readonly ProjectionService $projection,
        private readonly FrontAuthenticationService $authentication,
        private readonly FrontRenderer $renderer,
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
        );
        if ($target === null) {
            return HttpResponse::error(404, 'not_found', 'The path addresses nothing in the tower.');
        }

        // The credential of the request decides whether the answer is the public projection or
        // the full view. An absent credential is the public projection, and the public projection
        // is the safe side: the default is private (spec 9.3).
        $user = $this->authentication->authenticate($this->credentialOf($request));
        $complete = $user !== null;

        $projection = $this->projection->project($repository, $target, $complete);

        if ($this->wantsJson($request)) {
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

        return new HttpResponse(
            200,
            ['html' => $this->renderer->render($projection->toWire(), $this->titleOf($projection->toWire()))],
            [
                'Content-Type' => self::HTML_CONTENT_TYPE,
                'X-Tower-Front-View' => $complete ? 'full' : 'public',
                'X-Tower-Front-Provider' => $this->authentication->providerName(),
                'X-Tower-Front-Renderer' => $this->renderer->name(),
            ],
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
     * The credential of the request.
     *
     * The credential travels in the query of the request, because the front of this ticket is a
     * read only view and the answer is a document: a browser cannot send a header of its own.
     * The form the credential takes belongs to the authentication provider, not to the tower.
     */
    private function credentialOf(HttpRequest $request): ?string
    {
        $credential = $request->query[self::CREDENTIAL_PARAMETER] ?? null;
        if (is_string($credential) && $credential !== '') {
            return $credential;
        }
        return $request->bearer();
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
    }
}
