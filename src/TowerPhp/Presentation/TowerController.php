<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation;

use MeOwVERsE\TowerPhp\Application\Auth\AuthenticationException;
use MeOwVERsE\TowerPhp\Application\Auth\AuthenticationService;
use MeOwVERsE\TowerPhp\Application\Bootstrap\BootstrapService;
use MeOwVERsE\TowerPhp\Application\Dequeue\DequeueService;
use MeOwVERsE\TowerPhp\Application\Front\ActorProfileService;
use MeOwVERsE\TowerPhp\Application\Front\FrontAuthenticationService;
use MeOwVERsE\TowerPhp\Application\Front\IconUploadService;
use MeOwVERsE\TowerPhp\Application\Front\UserRegistrationService;
use MeOwVERsE\TowerPhp\Application\Lease\LeaseExtendService;
use MeOwVERsE\TowerPhp\Application\Lease\LeaseExtensionRefusedException;
use MeOwVERsE\TowerPhp\Application\Pull\PullService;
use MeOwVERsE\TowerPhp\Application\Push\PushService;
use MeOwVERsE\TowerPhp\Application\Queue\InvalidQueueRequestException;
use MeOwVERsE\TowerPhp\Application\Queue\QueueService;
use MeOwVERsE\TowerPhp\Domain\Bootstrap\BootstrapConfig;
use MeOwVERsE\TowerPhp\Domain\Bootstrap\BootstrapRegistration;
use MeOwVERsE\TowerPhp\Domain\Entries\CanonicalJson;
use MeOwVERsE\TowerPhp\Domain\Entries\Entry;
use MeOwVERsE\TowerPhp\Domain\Front\ActorNamespace;
use MeOwVERsE\TowerPhp\Domain\Front\ActorProfileOutcome;
use MeOwVERsE\TowerPhp\Domain\Front\UserOperationOutcome;
use MeOwVERsE\TowerPhp\Domain\Front\UserOperator;
use MeOwVERsE\TowerPhp\Domain\Repositories\IRepositoryRegistry;
use MeOwVERsE\TowerPhp\Domain\Time\IClock;
use MeOwVERsE\TowerPhp\Domain\Visibility\VisibilityEvaluator;
use MeOwVERsE\TowerPhp\Domain\Visibility\VisibilitySubject;
use MeOwVERsE\TowerPhp\Infrastructure\Bootstrap\BootstrapConfigProvider;
use MeOwVERsE\TowerPhp\Infrastructure\Http\HttpRequest;
use MeOwVERsE\TowerPhp\Infrastructure\Http\HttpResponse;

/**
 * The HTTP API of the tower (spec 3).
 *
 * The controller is the entry point of the presentation layer. It reads the request, calls the
 * application layer and writes the answer. It holds no rule of its own: every decision belongs
 * to the application layer or to the domain.
 */
final class TowerController
{
    /** The protocol version the tower speaks. */
    public const PROTOCOL_VERSION = 'v1';

    /** The operation that registers the first administrator of the tower. */
    public const BOOTSTRAP_REGISTER = 'bootstrap/register';

    /** The operation that asks whether the tower may still be initialized. */
    public const BOOTSTRAP_STATUS = 'bootstrap/status';

    /** The operation that registers a user of the front. */
    public const USERS = 'users';

    /** The operation on the actors of the front (TOWER-M2 design 5.7). */
    public const ACTORS = 'actors';

    public function __construct(
        private readonly IRepositoryRegistry $repositories,
        private readonly AuthenticationService $authentication,
        private readonly PullService $pull,
        private readonly PushService $push,
        private readonly QueueService $queue,
        private readonly DequeueService $dequeue,
        private readonly LeaseExtendService $leaseExtend,
        private readonly IClock $clock,
        private readonly ?BootstrapService $bootstrap = null,
        private readonly ?BootstrapConfigProvider $bootstrapConfig = null,
        private readonly ?UserRegistrationService $users = null,
        private readonly ?FrontAuthenticationService $frontAuthentication = null,
        private readonly ?IconUploadService $icons = null,
        private readonly ?ActorProfileService $actors = null,
    ) {
    }

    /**
     * Answers a request.
     */
    public function handle(HttpRequest $request): HttpResponse
    {
        $route = Route::parse($request->path);
        if ($route === null) {
            return $this->withVersion(
                HttpResponse::error(404, 'not_found', 'The path does not address the tower API.')
            );
        }

        if ($route->version !== self::PROTOCOL_VERSION) {
            return $this->withVersion(
                HttpResponse::error(
                    400,
                    'invalid_request',
                    'The protocol version ' . $route->version . ' is not supported.'
                )
            );
        }

        return $this->withVersion($this->dispatch($route, $request));
    }

    /**
     * Calls the operation the route names.
     */
    private function dispatch(Route $route, HttpRequest $request): HttpResponse
    {
        // The operations of the bootstrap are pre-authenticated (design 3.1). The credential of
        // the bootstrap is not a credential of the machine plane: it opens the registration of
        // the first administrator and nothing else, so the actor authentication does not apply
        // to it. The service of the bootstrap decides on its own whether the credential may be
        // used, and it decides that before it reads the credential (design 8.2).
        if ($route->operation === self::BOOTSTRAP_REGISTER
            || $route->operation === self::BOOTSTRAP_STATUS) {
            return $this->handleBootstrap($route, $request);
        }

        // The operations on the users open with the two credential planes of the design 8.3: the
        // session of a human user and the token of an actor. They are tried in turn, and the one
        // that went through is recorded. The permission itself is always decided by the role
        // (design 3.3.1).
        if ($route->operation === self::USERS
            || str_starts_with($route->operation, self::USERS . '/')) {
            return $this->handleUsers($route, $request);
        }

        // The upload of the icon of an actor (TOWER-M2 design 5.7) calls the same application
        // entrance as the upload of the icon of a user. The entry of the actor profile in the
        // ledger is the work of the piece that carries the actor profiles (design 5.5), and this
        // piece only wires the entrance.
        //
        // The entrance is behind the authentication of the machine plane: an icon of an actor is
        // written into the tower, and only a caller of the machine plane may write it. It is
        // therefore answered before the operations on the actors of the front, which open with
        // the two credential planes of the design 8.3.
        if (self::addressesActorIcon($route->operation)) {
            try {
                $caller = $this->authentication->authenticate($request->bearer());
            } catch (AuthenticationException $failure) {
                return HttpResponse::error(401, 'unauthorized', $failure->getMessage());
            }
            return $this->handleActorIconUpload($request);
        }

        // The operations on the actors of the front (TOWER-M2 design 5.7) open with the two
        // credential planes of the design 8.3 as well. The registration of an actor is a
        // management operation of the front, and the namespace of the actor comes from its
        // owner, so the credential of a human user is the one that carries it (design 4.2).
        if ($route->operation === self::ACTORS
            || str_starts_with($route->operation, self::ACTORS . '/')) {
            return $this->handleActors($route, $request);
        }

        try {
            $caller = $this->authentication->authenticate($request->bearer());
        } catch (AuthenticationException $failure) {
            return HttpResponse::error(401, 'unauthorized', $failure->getMessage());
        }

        return match ($route->operation) {
            'pull' => $this->handlePull($route, $request, $caller),
            'push' => $this->handlePush($route, $request, $caller),
            'queue' => $this->handleQueue($route, $request, $caller),
            'dequeue' => $this->handleDequeue($route, $request, $caller),
            'lease-extend' => $this->handleLeaseExtend($route, $request, $caller),
            'visibility' => $this->handleVisibility($route, $request, $caller),
            'test/expire-leases' => $this->handleExpireLeases($route, $caller),
            default => HttpResponse::error(404, 'not_found', 'The operation is not known.'),
        };
    }

    /**
     * The pull of the entries the caller may see (spec 3.2).
     */
    private function handlePull(Route $route, HttpRequest $request, $caller): HttpResponse
    {
        if ($request->method !== 'GET') {
            return HttpResponse::error(405, 'method_not_allowed', 'The pull is a GET request.');
        }
        $since = $request->query['since'] ?? '0';
        if (!preg_match('/^-?[0-9]+$/', $since)) {
            return HttpResponse::error(
                400,
                'invalid_request',
                'The since watermark must be a non negative integer.'
            );
        }
        $sinceValue = (int) $since;
        if ($sinceValue < 0) {
            return HttpResponse::error(
                400,
                'invalid_request',
                'The since watermark must be a non negative integer.'
            );
        }

        $repository = $this->repositories->open($route->repository);
        $result = $this->pull->pull($repository, $caller, $sinceValue);

        return HttpResponse::ok([
            'entries' => array_map(
                static fn (Entry $entry): array => $entry->toWire(),
                $result->entries
            ),
            'head_watermark' => $result->headWatermark,
        ]);
    }

    /**
     * The push of the entries of the request (spec 3.3).
     */
    private function handlePush(Route $route, HttpRequest $request, $caller): HttpResponse
    {
        if ($request->method !== 'POST') {
            return HttpResponse::error(405, 'method_not_allowed', 'The push is a POST request.');
        }
        $body = $request->jsonBody();
        if ($body === null || !isset($body['entries']) || !is_array($body['entries'])) {
            return HttpResponse::error(
                400,
                'invalid_request',
                'The push carries a list of entries.'
            );
        }

        $entries = [];
        foreach ($body['entries'] as $wire) {
            if (!is_array($wire)) {
                // An entry that is not a JSON object has no id and no kind, so it cannot even be
                // reported per entry. The whole request is refused in that case.
                return HttpResponse::error(
                    400,
                    'invalid_request',
                    'Every entry of a push must be a JSON object.'
                );
            }
            // An entry whose shape the tower cannot accept is not refused here: the inspection of
            // the push reports it per entry with the reason invalid_entry, so that one malformed
            // entry does not fail the whole batch (spec 3.3).
            $entries[] = Entry::fromWire($wire);
        }

        $repository = $this->repositories->open($route->repository);
        $results = $this->push->push($repository, $caller, $entries);

        return HttpResponse::ok([
            'results' => array_map(
                static fn ($result): array => $result->toWire(),
                $results
            ),
            'head_watermark' => $repository->headWatermark(),
        ]);
    }

    /**
     * The queue of a work item (spec 3.4).
     */
    private function handleQueue(Route $route, HttpRequest $request, $caller): HttpResponse
    {
        if ($request->method !== 'POST') {
            return HttpResponse::error(405, 'method_not_allowed', 'The queue is a POST request.');
        }
        $body = $request->jsonBody() ?? [];

        try {
            $result = $this->queue->queue(
                $this->repositories->open($route->repository),
                $caller,
                self::text($body, 'entry_id'),
                self::text($body, 'ticket_id'),
                self::text($body, 'target_role'),
                self::text($body, 'target_actor_pool'),
                self::text($body, 'body'),
            );
        } catch (InvalidQueueRequestException $failure) {
            return HttpResponse::error(400, 'invalid_request', $failure->getMessage());
        }

        return HttpResponse::ok([
            'results' => array_map(
                static fn ($result): array => $result->toWire(),
                $result->results
            ),
            'head_watermark' => $result->headWatermark,
        ]);
    }

    /**
     * The dequeue of a work item (spec 3.5).
     */
    private function handleDequeue(Route $route, HttpRequest $request, $caller): HttpResponse
    {
        if ($request->method !== 'POST') {
            return HttpResponse::error(405, 'method_not_allowed', 'The dequeue is a POST request.');
        }
        $body = $request->jsonBody() ?? [];

        $result = $this->dequeue->dequeue(
            $this->repositories->open($route->repository),
            $caller,
            self::text($body, 'target_role'),
            self::text($body, 'target_actor_pool'),
        );

        $lease = $result->lease;
        return HttpResponse::ok([
            'item' => $result->item?->toWire(),
            'lease' => $lease === null ? null : [
                'queue_item_id' => $lease->queueItemId,
                'claimed_by' => $lease->claimedBy,
                'claim_epoch' => $lease->claimEpoch,
                'expires_at' => $lease->expiresAt->format('Y-m-d\TH:i:s.v\Z'),
                'duration_seconds' => \MeOwVERsE\TowerPhp\Domain\Scope\Lease::DURATION_SECONDS,
            ],
            'claim' => $result->claim?->toWire(),
            'head_watermark' => $result->headWatermark,
        ]);
    }

    /**
     * The extension of a lease (spec 3.5).
     *
     * The extension is a dedicated operation. It moves the deadline of the lease forward and
     * keeps the claim epoch of the lease, so the reports of the holder keep the epoch they
     * carried before the extension.
     */
    private function handleLeaseExtend(Route $route, HttpRequest $request, $caller): HttpResponse
    {
        if ($request->method !== 'POST') {
            return HttpResponse::error(405, 'method_not_allowed', 'The lease extension is a POST request.');
        }
        $body = $request->jsonBody() ?? [];

        $queueItemId = self::text($body, 'queue_item_id');
        if ($queueItemId === null || $queueItemId === '') {
            return HttpResponse::error(
                400,
                'invalid_request',
                'The lease extension names the queue item it extends.'
            );
        }
        $claimEpoch = self::integer($body, 'claim_epoch');

        try {
            $result = $this->leaseExtend->extend(
                $this->repositories->open($route->repository),
                $caller,
                $queueItemId,
                $claimEpoch,
            );
        } catch (LeaseExtensionRefusedException $failure) {
            return HttpResponse::error(409, $failure->reason, $failure->getMessage());
        }

        $extension = $result->extension;
        return HttpResponse::ok([
            'lease' => [
                'queue_item_id' => $extension->queueItemId,
                'claimed_by' => $extension->claimedBy,
                'claim_epoch' => $extension->claimEpoch,
                'expires_at' => $extension->expiresAt->format('Y-m-d\TH:i:s.v\Z'),
                'duration_seconds' => \MeOwVERsE\TowerPhp\Domain\Scope\Lease::DURATION_SECONDS,
            ],
            'previous_expires_at' => $extension->previousExpiresAt->format('Y-m-d\TH:i:s.v\Z'),
            'extended_seconds' => $extension->extendedSeconds(),
            'head_watermark' => $result->headWatermark,
        ]);
    }

    /**
     * The evaluation of the visibility rules (spec 9.3).
     *
     * The probe carries the rules it must be evaluated against and the subject of the
     * evaluation. It lets a client ask the tower how it evaluates a rule set without writing
     * the rules into the ledger first.
     */
    private function handleVisibility(Route $route, HttpRequest $request, $caller): HttpResponse
    {
        if ($request->method !== 'GET') {
            return HttpResponse::error(405, 'method_not_allowed', 'The visibility probe is a GET request.');
        }
        $repository = $this->repositories->open($route->repository);
        $tree = $repository->domainTree();

        $rules = $repository->visibilityRules();
        $rawRules = $request->query['rules'] ?? '';
        if ($rawRules !== '') {
            $decoded = json_decode($rawRules, true);
            if (is_array($decoded)) {
                // The rules the probe carries are newer than the rules the ledger holds, and the
                // array order is their ledger order: the later entry is the newer setting.
                $order = 0;
                foreach ($rules as $held) {
                    $order = max($order, $held->watermark ?? 0);
                }
                foreach ($decoded as $rule) {
                    if (!is_array($rule)) {
                        continue;
                    }
                    $subject = $rule['subject'] ?? null;
                    $value = $rule['value'] ?? null;
                    if (!is_array($subject) || !is_string($value)) {
                        continue;
                    }
                    $type = $subject['type'] ?? '';
                    $subjectValue = $subject['value'] ?? '';
                    if (!is_string($type) || !is_string($subjectValue)) {
                        continue;
                    }
                    $order++;
                    $rules[] = new \MeOwVERsE\TowerPhp\Domain\Visibility\VisibilityRule(
                        new VisibilitySubject($type, $subjectValue),
                        $value,
                        $order,
                    );
                }
            }
        }

        $rawSubject = $request->query['subject'] ?? '';
        $subjectType = 'domain';
        $subjectValue = '';
        $domainId = null;
        $label = null;
        $milestone = null;
        if ($rawSubject !== '') {
            $decoded = json_decode($rawSubject, true);
            if (is_array($decoded)) {
                $subjectType = is_string($decoded['type'] ?? null) ? $decoded['type'] : 'domain';
                $subjectValue = is_string($decoded['value'] ?? null) ? $decoded['value'] : '';
                $domainId = is_string($decoded['domain_id'] ?? null) ? $decoded['domain_id'] : null;
                $label = is_string($decoded['label'] ?? null) ? $decoded['label'] : null;
                $milestone = is_string($decoded['milestone'] ?? null) ? $decoded['milestone'] : null;
            }
        } else {
            $subjectType = $request->query['subject_type'] ?? 'domain';
            $subjectValue = $request->query['value'] ?? '';
        }

        $evaluator = new VisibilityEvaluator($subjectType, $subjectValue, $domainId, $label, $milestone);
        $outcome = $evaluator->evaluate($rules, $tree);

        return HttpResponse::ok([
            'value' => $outcome['value'],
            'visible' => $outcome['visible'],
            'level' => $outcome['level']->name,
        ]);
    }

    /**
     * The test hook that expires the leases of a repository.
     *
     * The tower clock decides the expiry of a lease (spec 4.3). The hook lets a test move the
     * clock forward instead of waiting for the real time to pass.
     */
    private function handleExpireLeases(Route $route, $caller): HttpResponse
    {
        $repository = $this->repositories->open($route->repository);
        $expired = $repository->expireLeases($this->clock->now());
        return HttpResponse::ok([
            'expired' => $expired > 0,
            'repository' => $route->repositoryFullName(),
        ]);
    }

    /**
     * The operations of the bootstrap of the tower (TOWER-M2 design 3.2).
     *
     * The two operations share one shape: they need the service of the bootstrap and the
     * configuration of the bootstrap, and they need no credential of the machine plane.
     */
    private function handleBootstrap(Route $route, HttpRequest $request): HttpResponse
    {
        if ($this->bootstrap === null || $this->bootstrapConfig === null) {
            return HttpResponse::error(404, 'not_found', 'The operation is not known.');
        }
        $config = $this->bootstrapConfig->config();

        if ($route->operation === self::BOOTSTRAP_STATUS) {
            return $this->handleBootstrapStatus($request, $config);
        }
        return $this->handleBootstrapRegister($request, $config);
    }

    /**
     * The registration of the first administrator of the tower (TOWER-M2 design 3.2.1).
     *
     * The credential of the bootstrap travels in the body of the request as two members, and not
     * in an authorization header: the request is self contained, so that a curl call reproduces
     * it exactly.
     */
    private function handleBootstrapRegister(HttpRequest $request, BootstrapConfig $config): HttpResponse
    {
        if ($request->method !== 'POST') {
            return HttpResponse::error(405, 'method_not_allowed', 'The registration is a POST request.');
        }

        $body = $request->jsonBody();
        if ($body === null) {
            return HttpResponse::error(
                400,
                'invalid_request',
                'The registration carries a JSON object.',
            );
        }

        $outcome = $this->bootstrap->register($config, $body);

        if ($outcome->succeeded()) {
            return HttpResponse::ok($outcome->toWire());
        }

        return match ($outcome->outcome) {
            BootstrapRegistration::OUTCOME_ADMINISTRATOR_EXISTS => HttpResponse::error(
                409,
                $outcome->reason,
                $outcome->detail,
            ),
            BootstrapRegistration::OUTCOME_UNAVAILABLE => HttpResponse::error(
                401,
                $outcome->reason,
                $outcome->detail,
            ),
            default => HttpResponse::error(400, $outcome->reason, $outcome->detail),
        };
    }

    /**
     * The status of the bootstrap of the tower (TOWER-M2 design 3.2.2).
     *
     * The status needs no credential. It holds no password and no path of the configuration
     * file: it says whether the tower may be initialized and whether an administrator was
     * registered already.
     */
    private function handleBootstrapStatus(HttpRequest $request, BootstrapConfig $config): HttpResponse
    {
        if ($request->method !== 'GET') {
            return HttpResponse::error(405, 'method_not_allowed', 'The status is a GET request.');
        }
        return HttpResponse::ok($this->bootstrap->status($config)->toWire());
    }

    /**
     * The operations on the users of the front (TOWER-M2 design 3.3).
     *
     * The operations are four: the registration, the list, the detail and the change of a user.
     * They share one shape: the credential of the request is resolved into a caller first, and
     * the service of the users decides what the caller may do.
     *
     * The credential is resolved out of the two planes of the design 8.3: the session of a human
     * user and the token of an actor. A request that carries no credential at all is refused
     * with a 401, and a request that carries a credential that is not the one of an
     * administrator is refused with a 403 `permission_denied`: the difference between the two is
     * the difference between an authentication and an authorization (design 3.3.1 and 3.6).
     */
    private function handleUsers(Route $route, HttpRequest $request): HttpResponse
    {
        if ($this->users === null) {
            return HttpResponse::error(404, 'not_found', 'The operation is not known.');
        }

        $operator = $this->operatorOf($request);
        if ($operator === null) {
            return HttpResponse::error(
                401,
                'unauthorized',
                'The request carries no credential of a user.',
            );
        }

        $segments = array_values(array_filter(
            explode('/', $route->operation),
            static fn (string $s): bool => $s !== '',
        ));
        $userName = $segments[1] ?? '';

        // The upload of the icon of a user is the API plane of the upload (TOWER-M2 design 5.7).
        // It calls the same application entrance as the front plane, so that the rules of the
        // icon live in one place.
        if ($userName !== '' && ($segments[2] ?? '') === 'icon') {
            return $this->handleUserIconUpload($request, $operator, $userName);
        }

        if ($userName === '') {
            if ($request->method === 'GET') {
                return $this->handleUserList($operator);
            }
            if ($request->method === 'POST') {
                return $this->handleUserRegister($request, $operator);
            }
            return HttpResponse::error(405, 'method_not_allowed', 'The operation is not known.');
        }

        if ($request->method === 'GET') {
            return $this->handleUserDetail($operator, $userName);
        }
        if ($request->method === 'PATCH') {
            return $this->handleUserUpdate($request, $operator, $userName);
        }
        if ($request->method === 'DELETE') {
            return $this->handleUserDelete($operator, $userName);
        }
        return HttpResponse::error(405, 'method_not_allowed', 'The operation is not known.');
    }

    /**
     * The operations on the actors of the front (TOWER-M2 design 5.7).
     *
     * The operations are three: the registration, the change and the list of the actors of an
     * owner. They share one shape: the credential of the request is resolved into a caller first,
     * and the service of the actors decides what the caller may do.
     *
     * The credential is resolved out of the two planes of the design 8.3, exactly as the
     * operations on the users do it. A request that carries no credential at all is refused with
     * a 401, and a request that carries a credential of a caller that may not do the operation is
     * refused with a 403 `permission_denied`: the difference between the two is the difference
     * between an authentication and an authorization (design 3.3.1 and 3.6).
     */
    private function handleActors(Route $route, HttpRequest $request): HttpResponse
    {
        if ($this->actors === null) {
            return HttpResponse::error(404, 'not_found', 'The operation is not known.');
        }

        $operator = $this->operatorOf($request);
        if ($operator === null) {
            return HttpResponse::error(
                401,
                'unauthorized',
                'The request carries no credential of a user.',
            );
        }

        $segments = array_values(array_filter(
            explode('/', $route->operation),
            static fn (string $s): bool => $s !== '',
        ));
        $namespace = $segments[1] ?? '';
        $actorId = $segments[2] ?? '';

        if ($namespace === '' || $actorId === '') {
            if ($request->method === 'GET') {
                return $this->handleActorList($route, $operator);
            }
            if ($request->method === 'POST') {
                return $this->handleActorRegister($route, $request, $operator);
            }
            return HttpResponse::error(405, 'method_not_allowed', 'The operation is not known.');
        }

        if ($request->method === 'GET') {
            return $this->handleActorDetail($route, $operator, $namespace, $actorId);
        }
        if ($request->method === 'PATCH') {
            return $this->handleActorUpdate($route, $request, $operator, $namespace, $actorId);
        }
        return HttpResponse::error(405, 'method_not_allowed', 'The operation is not known.');
    }

    /**
     * The registration of an actor (TOWER-M2 design 5.7).
     *
     * The answer carries the identity of the actor, its namespace and its display name. The
     * registration goes through the Push of the tower, and the answer of the API is the answer of
     * that Push (design 5.7).
     */
    private function handleActorRegister(
        Route $route,
        HttpRequest $request,
        UserOperator $operator,
    ): HttpResponse {
        $body = $request->jsonBody();
        if ($body === null) {
            return HttpResponse::error(
                400,
                'invalid_request',
                'The registration carries a JSON object.',
            );
        }

        $outcome = $this->actors->register(
            $operator,
            $this->repositories->open($route->repository),
            $body,
        );
        if ($outcome->succeeded() && $outcome->profile !== null) {
            return HttpResponse::ok([
                'status' => 'ok',
                'actor_id' => $outcome->profile->identity(),
                'namespace' => $outcome->profile->namespace,
                'display_name' => $outcome->profile->displayName,
            ]);
        }
        return $this->actorError($outcome);
    }

    /**
     * The change of an actor (TOWER-M2 design 5.7).
     *
     * The change is append only: it is recorded as a new entry of the ledger, and the old entry
     * stays there (design 5.5). The answer carries the merged view of the identity, so the
     * fields the request did not name keep the value they had.
     */
    private function handleActorUpdate(
        Route $route,
        HttpRequest $request,
        UserOperator $operator,
        string $namespace,
        string $actorId,
    ): HttpResponse {
        $body = $request->jsonBody();
        if ($body === null) {
            return HttpResponse::error(
                400,
                'invalid_request',
                'The change carries a JSON object.',
            );
        }

        $outcome = $this->actors->update(
            $operator,
            $this->repositories->open($route->repository),
            $namespace,
            $actorId,
            $body,
        );
        if ($outcome->succeeded() && $outcome->profile !== null) {
            return HttpResponse::ok([
                'status' => 'ok',
            ] + $outcome->profile->toWire());
        }
        return $this->actorError($outcome);
    }

    /**
     * The detail of one actor (TOWER-M2 design 5.5).
     */
    private function handleActorDetail(
        Route $route,
        UserOperator $operator,
        string $namespace,
        string $actorId,
    ): HttpResponse {
        if (!$operator->mayAdministerUsers()
            && ActorNamespace::ofUser($operator->userId()) !== $namespace) {
            // The refusal comes before the ledger is read, so that the existence of another
            // actor is never revealed (design 3.6).
            return HttpResponse::error(
                403,
                'permission_denied',
                'Only the owner of the namespace may read an actor of it.',
            );
        }

        $profile = $this->actors->profileOf(
            $this->repositories->open($route->repository),
            $namespace,
            $actorId,
        );
        if ($profile === null) {
            return HttpResponse::error(
                404,
                'not_found',
                'The ledger holds no actor profile of that identity.',
            );
        }

        return HttpResponse::ok([
            'status' => 'ok',
        ] + $profile->toWire());
    }

    /**
     * The list of the actors of the caller (TOWER-M2 design 5.5).
     *
     * The list holds the actors of the namespace of the caller. A caller that owns no namespace
     * of its own reads nothing: the namespace of an actor comes from its owner (design 4.2), and
     * an administrator reads the actors of every namespace.
     */
    private function handleActorList(Route $route, UserOperator $operator): HttpResponse
    {
        $namespace = ActorNamespace::ofUser($operator->userId());
        if ($namespace === '' && !$operator->mayAdministerUsers()) {
            return HttpResponse::error(
                403,
                'permission_denied',
                'The caller owns no namespace of its own.',
            );
        }

        $outcome = $this->actors->list($this->repositories->open($route->repository), $namespace);
        if (!$outcome->succeeded()) {
            return $this->actorError($outcome);
        }

        $actors = [];
        foreach ($outcome->profiles as $profile) {
            $actors[] = $profile->toWire();
        }
        return HttpResponse::ok([
            'status' => 'ok',
            'actors' => $actors,
            'count' => count($actors),
        ]);
    }

    /**
     * The error answer of an operation on the actors (TOWER-M2 design 3.6).
     *
     * The envelope is the one of the conformance rule `tower-error-envelope-v1`: the body carries
     * a code, a detail and the status "error".
     */
    private function actorError(ActorProfileOutcome $outcome): HttpResponse
    {
        return HttpResponse::error($outcome->status(), $outcome->reason, $outcome->detail);
    }

    /**
     * The caller of a request on the users (TOWER-M2 design 8.3).
     *
     * The two credential planes are tried in turn and the one that went through is recorded. A
     * request that carries no credential at all, or one that carries a credential that neither
     * plane knows, is refused with a 401.
     *
     * @param HttpRequest $request The request.
     */
    private function operatorOf(HttpRequest $request): ?UserOperator
    {
        $bearer = $request->bearer();
        if ($bearer === null || trim($bearer) === '') {
            return null;
        }
        $credential = trim($bearer);

        // The session of a human user comes first: it is the credential of the front, and the
        // role of the account decides the permission (design 8.3).
        if ($this->frontAuthentication !== null) {
            $user = $this->frontAuthentication->authenticate($credential);
            if ($user !== null) {
                return UserOperator::ofUser($user);
            }
        }

        // The token of an actor of the machine plane comes second. An actor token carries no
        // role, so only a boss actor may administer the users (design 8.3).
        try {
            $caller = $this->authentication->authenticate($credential);
        } catch (AuthenticationException) {
            return null;
        }
        return UserOperator::ofActor($caller->actorId);
    }

    /**
     * The registration of a user of the front (TOWER-M2 design 3.3.1).
     *
     * The answer carries no session token: the user that was registered signs in on its own
     * (design 3.3.1).
     */
    private function handleUserRegister(HttpRequest $request, UserOperator $operator): HttpResponse
    {
        $body = $request->jsonBody();
        if ($body === null) {
            return HttpResponse::error(
                400,
                'invalid_request',
                'The registration carries a JSON object.',
            );
        }

        $outcome = $this->users->register($operator, $body);
        if ($outcome->succeeded() && $outcome->user !== null) {
            return HttpResponse::ok([
                'status' => 'ok',
                'user_id' => $outcome->user->userId,
                'user_name' => $outcome->user->userName,
                'role' => $outcome->user->role,
                'display_name' => $outcome->user->displayName,
            ]);
        }
        return $this->userError($outcome);
    }

    /**
     * The list of the users of the front (TOWER-M2 design 3.3.2).
     *
     * Only an administrator reads the list. The answer holds no hash of a password and no
     * session (design 3.3.2).
     */
    private function handleUserList(UserOperator $operator): HttpResponse
    {
        $outcome = $this->users->list($operator);
        if (!$outcome->succeeded()) {
            return $this->userError($outcome);
        }
        $users = [];
        foreach ($outcome->users as $summary) {
            $users[] = $summary->toWire();
        }
        return HttpResponse::ok([
            'status' => 'ok',
            'users' => $users,
            'count' => count($users),
        ]);
    }

    /**
     * The detail of one user of the front (TOWER-M2 design 3.3.3).
     */
    private function handleUserDetail(UserOperator $operator, string $userName): HttpResponse
    {
        $outcome = $this->users->detail($operator, $userName);
        if ($outcome->succeeded() && $outcome->user !== null) {
            return HttpResponse::ok([
                'status' => 'ok',
            ] + $outcome->user->toWire());
        }
        return $this->userError($outcome);
    }

    /**
     * The change of a user of the front (TOWER-M2 design 3.3.4).
     */
    private function handleUserUpdate(
        HttpRequest $request,
        UserOperator $operator,
        string $userName,
    ): HttpResponse {
        $body = $request->jsonBody();
        if ($body === null) {
            return HttpResponse::error(
                400,
                'invalid_request',
                'The change carries a JSON object.',
            );
        }
        $outcome = $this->users->update($operator, $userName, $body);
        if ($outcome->succeeded() && $outcome->user !== null) {
            return HttpResponse::ok([
                'status' => 'ok',
            ] + $outcome->user->toWire());
        }
        return $this->userError($outcome);
    }

    /**
     * The deletion of a user of the front (TOWER-M2 design 3.3.5).
     */
    private function handleUserDelete(UserOperator $operator, string $userName): HttpResponse
    {
        $outcome = $this->users->delete($operator, $userName);
        if ($outcome->succeeded()) {
            return HttpResponse::ok([
                'status' => 'ok',
                'deleted' => $outcome->deleted,
            ]);
        }
        return $this->userError($outcome);
    }

    /**
     * The error answer of an operation on the users (TOWER-M2 design 3.6).
     *
     * The envelope is the one of the conformance rule `tower-error-envelope-v1`: the body carries
     * a code, a detail and the status "error".
     */
    private function userError(UserOperationOutcome $outcome): HttpResponse
    {
        return HttpResponse::error($outcome->status(), $outcome->reason, $outcome->detail);
    }

    /**
     * Whether the operation addresses the upload of the icon of an actor (TOWER-M2 design 5.7).
     *
     * The operation is `actors/{namespace}/{actor_id}/icon`: the namespace and the name of the
     * actor, and the segment `icon` at the end.
     *
     * @param string $operation The operation of the route.
     */
    private static function addressesActorIcon(string $operation): bool
    {
        $segments = array_values(array_filter(
            explode('/', $operation),
            static fn (string $s): bool => $s !== '',
        ));
        return count($segments) === 4
            && $segments[0] === self::ACTORS
            && $segments[3] === 'icon';
    }

    /**
     * The upload of the icon of an actor (TOWER-M2 design 5.7).
     *
     * The request is a multipart one, and it carries one file in the field `icon`. The bytes are
     * looked at by the service, and the extension of the name of the file says nothing about the
     * format of the image (design 5.4).
     *
     * The answer carries the identification of the icon: `{"status":"ok","icon_id":"..."}`. The
     * entry of the actor profile in the ledger is the work of the piece that carries the actor
     * profiles (design 5.5): the icon travels out of the tower with its identification, and the
     * entry of the ledger carries the identification and not the bytes.
     *
     * @param HttpRequest $request The request.
     */
    private function handleActorIconUpload(HttpRequest $request): HttpResponse
    {
        if ($this->icons === null) {
            return HttpResponse::error(404, 'not_found', 'The operation is not known.');
        }
        if ($request->method !== 'POST') {
            return HttpResponse::error(405, 'method_not_allowed', 'The upload of an icon is a POST request.');
        }

        $file = $request->files()[IconUploadService::FIELD_NAME] ?? null;
        $bytes = $file === null ? null : $file->bytes();
        if ($bytes === null) {
            return HttpResponse::error(
                400,
                IconUploadService::REASON_INVALID_ICON,
                'The upload carries one file in the field "' . IconUploadService::FIELD_NAME . '".',
            );
        }

        $outcome = $this->icons->uploadActor($bytes);
        if (!$outcome->succeeded()) {
            return HttpResponse::error($outcome->status(), $outcome->reason, $outcome->detail);
        }

        return HttpResponse::ok([
            'status' => 'ok',
            'icon_id' => $outcome->iconId,
        ]);
    }

    /**
     * The upload of the icon of a user (TOWER-M2 design 5.7).
     *
     * The request is a multipart one, and it carries one file in the field `icon`. The bytes are
     * looked at by the service, and the extension of the name of the file says nothing about the
     * format of the image (design 5.4).
     *
     * The answer carries the identification of the icon: `{"status":"ok","icon_id":"..."}`.
     *
     * @param HttpRequest $request The request.
     * @param UserOperator $operator The caller.
     * @param string $userName The name of the user whose icon is uploaded.
     */
    private function handleUserIconUpload(
        HttpRequest $request,
        UserOperator $operator,
        string $userName,
    ): HttpResponse {
        if ($this->icons === null) {
            return HttpResponse::error(404, 'not_found', 'The operation is not known.');
        }
        if ($request->method !== 'POST') {
            return HttpResponse::error(405, 'method_not_allowed', 'The upload of an icon is a POST request.');
        }

        $file = $request->files()[IconUploadService::FIELD_NAME] ?? null;
        $bytes = $file === null ? null : $file->bytes();
        if ($bytes === null) {
            return HttpResponse::error(
                400,
                IconUploadService::REASON_INVALID_ICON,
                'The upload carries one file in the field "' . IconUploadService::FIELD_NAME . '".',
            );
        }

        $outcome = $this->icons->upload($operator, $userName, $bytes);
        if (!$outcome->succeeded()) {
            return HttpResponse::error($outcome->status(), $outcome->reason, $outcome->detail);
        }

        return HttpResponse::ok([
            'status' => 'ok',
            'icon_id' => $outcome->iconId,
        ]);
    }

    /**
     * Adds the protocol version header to the response.
     */
    private function withVersion(HttpResponse $response): HttpResponse
    {
        return new HttpResponse(
            $response->status,
            $response->body,
            array_merge($response->headers, [Route::VERSION_HEADER => self::PROTOCOL_VERSION]),
        );
    }

    /**
     * Reads a text member of the request body.
     *
     * @param array<string, mixed> $body The decoded request body.
     */
    private static function text(array $body, string $name): ?string
    {
        $value = $body[$name] ?? null;
        return is_string($value) ? $value : null;
    }

    /**
     * Reads an integer member of the request body.
     *
     * A member that is present but is not an integer is read as absent: the caller decides what
     * an absent member means, and the shape of the request is checked there.
     *
     * @param array<string, mixed> $body The decoded request body.
     */
    private static function integer(array $body, string $name): ?int
    {
        $value = $body[$name] ?? null;
        return is_int($value) ? $value : null;
    }
}
