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
     * The value of a cookie of the request, or null when the request carries no such cookie.
     *
     * The cookies travel in the header of the request, so the request reads them out of it. The
     * name of the cookie is matched exactly, apart from the surrounding spaces.
     *
     * @param string $name The name of the cookie.
     */
    public function cookie(string $name): ?string
    {
        $header = $this->headers['cookie'] ?? null;
        if ($header === null || $header === '') {
            return null;
        }
        foreach (explode(';', $header) as $part) {
            $part = trim($part);
            if ($part === '') {
                continue;
            }
            $separator = strpos($part, '=');
            if ($separator === false) {
                continue;
            }
            if (substr($part, 0, $separator) !== $name) {
                continue;
            }
            $value = trim(substr($part, $separator + 1));
            return $value === '' ? null : $value;
        }
        return null;
    }

    /**
     * The decoded form body, or null when the body is empty or is not a form.
     *
     * The body of a form is a list of name and value pairs, encoded as a query string. The
     * password of a user travels in such a body.
     *
     * @return array<string, string>|null
     */
    public function formBody(): ?array
    {
        $contentType = $this->headers['content-type'] ?? '';
        if (!str_contains(strtolower($contentType), 'application/x-www-form-urlencoded')) {
            return null;
        }
        if (trim($this->body) === '') {
            return null;
        }
        $fields = [];
        parse_str($this->body, $parsed);
        if (!is_array($parsed)) {
            return null;
        }
        foreach ($parsed as $name => $value) {
            $fields[(string) $name] = is_array($value) ? (string) reset($value) : (string) $value;
        }
        return $fields;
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

    /**
     * The files of a multipart request, keyed by the name of the field they came in.
     *
     * The tower reads no framework for the multipart: the files travel in the superglobal
     * `$_FILES`, and the raw body of a multipart request is empty for the parser of PHP. The
     * name of the field is the name the sender used, so that the caller asks for the field it
     * expects and not for the first file of the request.
     *
     * A request that is not a multipart carries no file at all, and the method answers an empty
     * list.
     *
     * @return array<string, HttpUploadedFile>
     */
    public function files(): array
    {
        $files = [];
        foreach ($_FILES as $field => $file) {
            if (!is_array($file) || !isset($file['name']) || !is_string($file['name'])) {
                continue;
            }
            $files[(string) $field] = new HttpUploadedFile(
                $file['name'],
                is_string($file['type'] ?? null) ? $file['type'] : '',
                (int) ($file['size'] ?? 0),
                is_string($file['tmp_name'] ?? null) ? $file['tmp_name'] : '',
                (int) ($file['error'] ?? UPLOAD_ERR_NO_FILE),
            );
        }
        return $files;
    }
}
