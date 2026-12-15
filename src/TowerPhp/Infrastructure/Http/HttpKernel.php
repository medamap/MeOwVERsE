<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Infrastructure\Http;

use MeOwVERsE\TowerPhp\Presentation\FrontRoute;
use MeOwVERsE\TowerPhp\Presentation\Front\FrontController;
use MeOwVERsE\TowerPhp\Presentation\Route;
use MeOwVERsE\TowerPhp\Presentation\TowerController;

/**
 * The entry point of the tower.
 *
 * The front controller builds the request out of the superglobals, calls the controller of the
 * presentation layer and writes the answer. It holds no rule.
 *
 * The tower answers two kinds of paths (spec 9.2):
 *
 * - the paths under /{name}.mewmew/api belong to the protocol and go to the tower controller,
 * - every other path under /{name}.mewmew belongs to the front and goes to the front controller.
 *
 * The answer of the front may be a document of HTML or a JSON document, so the content type of
 * the answer is not fixed here: the controller that answered says which it is.
 */
final class HttpKernel
{
    public function __construct(
        private readonly TowerController $controller,
        private readonly ?FrontController $front = null,
    ) {
    }

    /**
     * Answers the request that is being handled and returns the status of the exit code.
     */
    public function run(): int
    {
        try {
            $request = HttpRequest::fromGlobals();
            $response = $this->answer($request);
        } catch (\Throwable $failure) {
            $response = HttpResponse::error(500, 'internal_error', $failure->getMessage());
        }

        http_response_code($response->status);
        $contentType = $response->headers['Content-Type'] ?? 'application/json; charset=utf-8';
        header('Content-Type: ' . $contentType);
        foreach ($response->headers as $name => $value) {
            if ($name === 'Content-Type') {
                continue;
            }
            header($name . ': ' . $value);
        }
        // A response may set more than one cookie, and the header is written once per value.
        foreach ($response->cookies as $cookie) {
            header('Set-Cookie: ' . $cookie, false);
        }
        echo $this->bodyOf($response);

        return $response->status >= 400 ? 1 : 0;
    }

    /**
     * Answers a request.
     *
     * @param HttpRequest $request The request.
     */
    public function answer(HttpRequest $request): HttpResponse
    {
        // The API entry of a repository belongs to the protocol. Every other path of the same
        // repository belongs to the front.
        if ($this->addressesApi($request->path)) {
            return $this->controller->handle($request);
        }

        // The sign in at the root of the tower carries no repository, so it is answered before a
        // repository is resolved. The path of a repository carries the .mewmew suffix, so the
        // path /login names no repository and no existing route is broken by it.
        if ($this->front !== null && $this->addressesRootLogin($request->path)) {
            return $this->front->handleRootLogin($request);
        }

        $frontRoute = FrontRoute::parse($request->path);
        if ($frontRoute === null || $this->front === null) {
            return $this->controller->handle($request);
        }
        return $this->front->handle($frontRoute, $request);
    }

    /**
     * Whether the path addresses the sign in at the root of the tower.
     *
     * The path is exactly /login. A path that names a repository is not one of them, because the
     * name of a repository carries the .mewmew suffix.
     */
    private function addressesRootLogin(string $path): bool
    {
        $segments = array_values(array_filter(explode('/', $path), static fn (string $s): bool => $s !== ''));
        return count($segments) === 1 && $segments[0] === FrontController::LOGIN_SEGMENT;
    }

    /**
     * Whether the path addresses the API of a repository.
     */
    private function addressesApi(string $path): bool
    {
        $segments = array_values(array_filter(explode('/', $path), static fn (string $s): bool => $s !== ''));
        if ($segments === []) {
            return false;
        }
        if (!str_ends_with($segments[0], FrontRoute::REPOSITORY_SUFFIX)) {
            return false;
        }
        return ($segments[1] ?? '') === 'api';
    }

    /**
     * The body of the response.
     *
     * The front may answer with a document of HTML, and the API always answers with JSON. The
     * body of the front carries the document under the member html, so that the kernel does not
     * have to know the shape of the answer of the front. The static assets of the front carry
     * their bytes under the member binary, and they are written as they are.
     */
    private function bodyOf(HttpResponse $response): string
    {
        if (isset($response->body['binary']) && is_string($response->body['binary'])) {
            return $response->body['binary'];
        }
        if (isset($response->body['html']) && is_string($response->body['html'])) {
            return $response->body['html'];
        }
        return json_encode(
            $response->body,
            JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES | JSON_PRESERVE_ZERO_FRACTION
        );
    }
}
