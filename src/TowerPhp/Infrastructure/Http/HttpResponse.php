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
     * @param array<int, string> $cookies The values of the Set-Cookie headers of the response.
     *                                          A response may set more than one cookie, and the
     *                                          header is written once per value.
     */
    public function __construct(
        public readonly int $status,
        public readonly array $body = [],
        public readonly array $headers = [],
        public readonly array $cookies = [],
    ) {
    }

    /**
     * The response of a request that answered with bytes of its own.
     *
     * The body of the answer is not a document and not a JSON object, but the bytes of a static
     * asset. The bytes travel under the member `binary`, and the kernel writes them as they are.
     *
     * @param int $status The HTTP status code.
     * @param string $content The bytes of the answer.
     * @param array<string, string> $headers The headers of the response.
     */
    public static function binary(int $status, string $content, array $headers = []): self
    {
        return new self($status, ['binary' => $content], $headers);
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
