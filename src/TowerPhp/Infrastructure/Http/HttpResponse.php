<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Infrastructure\Http;

/**
 * One HTTP response the tower sends.
 *
 * The envelope of the error responses is fixed: the body carries a code, a detail and the
 * status "error". The code is snake case.
 */
final class HttpResponse
{
    /**
     * @param int $status The HTTP status code.
     * @param array<string, mixed> $body The body of the response.
     * @param array<string, string> $headers The headers of the response.
     */
    public function __construct(
        public readonly int $status,
        public readonly array $body = [],
        public readonly array $headers = [],
    ) {
    }

    /**
     * The response of a request that succeeded.
     *
     * @param array<string, mixed> $body The body of the response.
     */
    public static function ok(array $body): self
    {
        return new self(200, $body);
    }

    /**
     * The response that sends the browser somewhere else.
     *
     * The body is empty, because the address of the answer is in the Location header.
     *
     * @param string $location The address the browser is sent to.
     * @param array<string, string> $headers The headers of the response.
     */
    public static function redirect(string $location, array $headers = []): self
    {
        $headers['Location'] = $location;
        return new self(302, ['html' => ''], $headers);
    }

    /**
     * The response of a request the tower refused.
     *
     * @param string $code The machine readable reason code.
     * @param string $detail The human readable detail.
     */
    public static function error(int $status, string $code, string $detail): self
    {
        return new self($status, [
            'code' => $code,
            'detail' => $detail,
            'status' => 'error',
        ]);
    }
}
