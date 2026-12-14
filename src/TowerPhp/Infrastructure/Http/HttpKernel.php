<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Infrastructure\Http;

use MeOwVERsE\TowerPhp\Presentation\Route;
use MeOwVERsE\TowerPhp\Presentation\TowerController;

/**
 * The entry point of the tower.
 *
 * The front controller builds the request out of the superglobals, calls the controller of the
 * presentation layer and writes the answer. It holds no rule.
 */
final class HttpKernel
{
    public function __construct(private readonly TowerController $controller)
    {
    }

    /**
     * Answers the request that is being handled and returns the status of the exit code.
     */
    public function run(): int
    {
        try {
            $request = HttpRequest::fromGlobals();
            $response = $this->controller->handle($request);
        } catch (\Throwable $failure) {
            $response = HttpResponse::error(500, 'internal_error', $failure->getMessage());
        }

        http_response_code($response->status);
        header('Content-Type: application/json; charset=utf-8');
        foreach ($response->headers as $name => $value) {
            header($name . ': ' . $value);
        }
        echo json_encode(
            $response->body,
            JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES | JSON_PRESERVE_ZERO_FRACTION
        );

        return $response->status >= 400 ? 1 : 0;
    }
}
