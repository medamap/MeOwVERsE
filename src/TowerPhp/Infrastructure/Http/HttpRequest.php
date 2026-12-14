<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Infrastructure\Http;

/**
 * One HTTP request the tower received.
 *
 * The presentation layer builds this object out of the PHP superglobals and hands it to the
 * application layer. The application layer never reads the superglobals itself.
 */
final class HttpRequest
{
    /**
     * @param string $method The HTTP method.
     * @param string $path The path of the request.
     * @param array<string, string> $query The query parameters.
     * @param array<string, string> $headers The headers, with the names in lower case.
     * @param string $body The raw body of the request.
     */
    public function __construct(
        public readonly string $method,
        public readonly string $path,
        public readonly array $query,
        public readonly array $headers,
        public readonly string $body,
    ) {
    }

    /**
     * Builds the request out of the PHP superglobals.
     */
    public static function fromGlobals(): self
    {
        $method = strtoupper((string) ($_SERVER['REQUEST_METHOD'] ?? 'GET'));
        $uri = (string) ($_SERVER['REQUEST_URI'] ?? '/');
        $path = parse_url($uri, PHP_URL_PATH);
        $path = is_string($path) ? $path : '/';

        $query = [];
        foreach ($_GET as $name => $value) {
            $query[(string) $name] = is_array($value) ? (string) reset($value) : (string) $value;
        }

        $headers = [];
        foreach ($_SERVER as $name => $value) {
            if (str_starts_with((string) $name, 'HTTP_')) {
                $header = strtolower(str_replace('_', '-', substr((string) $name, 5)));
                $headers[$header] = (string) $value;
            }
        }
        if (isset($_SERVER['CONTENT_TYPE'])) {
            $headers['content-type'] = (string) $_SERVER['CONTENT_TYPE'];
        }

        $body = (string) file_get_contents('php://input');

        return new self($method, $path, $query, $headers, $body);
    }

    /** The value of the authorization header without the scheme, or null when it is absent. */
    public function bearer(): ?string
    {
        $value = $this->headers['authorization'] ?? null;
        if ($value === null) {
            return null;
        }
        if (!preg_match('/^Bearer\s+(.*)$/i', trim($value), $matches)) {
            return null;
        }
        return trim($matches[1]);
    }

    /**
     * The decoded JSON body, or null when the body is empty or is not a JSON object.
     *
     * @return array<string, mixed>|null
     */
    public function jsonBody(): ?array
    {
        if (trim($this->body) === '') {
            return null;
        }
        $decoded = json_decode($this->body, true);
        return is_array($decoded) ? $decoded : null;
    }
}
