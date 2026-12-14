<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Entries;

/**
 * Canonical JSON form used as the sha256 preimage of an entry payload.
 *
 * The rules are fixed by tests/conformance/v1/entries.canonical.json and by
 * docs/tower/conformance.md 3.1 (canonical form id: tower-canonical-json-v1).
 *
 * This type depends on nothing outside the PHP standard library, so the C# and the PHP
 * implementation can reproduce it independently. The C# counterpart is
 * tests/conformance/ConformanceHarness/Domain/CanonicalJson.cs. Both implementations must
 * produce the same digest for the same payload.
 */
final class CanonicalJson
{
    /** The identifier of the canonical form this implementation produces. */
    public const string FORM_ID = 'tower-canonical-json-v1';

    /**
     * Serializes a decoded JSON value into its canonical form.
     *
     * The value is the result of json_decode with assoc = true. Arrays are PHP arrays whose
     * keys are 0..n-1 (JSON arrays) and objects are PHP arrays whose keys are strings
     * (JSON objects). The two are told apart by the key type.
     *
     * @param mixed $value The decoded JSON value.
     */
    public static function serialize(mixed $value): string
    {
        if ($value === null) {
            return 'null';
        }
        if (is_bool($value)) {
            return $value ? 'true' : 'false';
        }
        if (is_int($value)) {
            return (string) $value;
        }
        if (is_float($value)) {
            // The canonical form carries integers only. A value that arrived as a float but
            // holds an integral number is written as that integer; anything else is refused.
            if (floor($value) !== $value) {
                throw new CanonicalFormException(
                    'The canonical form supports integers only: ' . json_encode($value) . '.');
            }
            return (string) (int) $value;
        }
        if (is_string($value)) {
            return self::writeString($value);
        }
        if (is_array($value)) {
            return self::isList($value) ? self::writeArray($value) : self::writeObject($value);
        }
        throw new CanonicalFormException('Unsupported JSON value: ' . get_debug_type($value) . '.');
    }

    /**
     * Parses JSON text and writes its canonical form.
     *
     * @param string $json The JSON text.
     */
    public static function canonicalize(string $json): string
    {
        return self::serialize(self::decode($json));
    }

    /**
     * Computes the lowercase hexadecimal sha256 of the canonical form of a decoded JSON value.
     *
     * @param mixed $value The decoded JSON value.
     */
    public static function sha256(mixed $value): string
    {
        return hash('sha256', self::serialize($value));
    }

    /**
     * Computes the lowercase hexadecimal sha256 of the canonical form of JSON text.
     *
     * @param string $json The JSON text.
     */
    public static function sha256OfText(string $json): string
    {
        return hash('sha256', self::canonicalize($json));
    }

    /**
     * Decodes JSON text into the array form this class serializes.
     *
     * @param string $json The JSON text.
     *
     * @return array<int|string, mixed>
     */
    public static function decode(string $json): array
    {
        $decoded = json_decode($json, true, 512, JSON_THROW_ON_ERROR);
        if (!is_array($decoded)) {
            throw new CanonicalFormException('The canonical form preimage must be a JSON object or array.');
        }
        return $decoded;
    }

    /**
     * Writes an object: the members are sorted by name in ascending code point order.
     *
     * @param array<string, mixed> $members The members of the object.
     */
    private static function writeObject(array $members): string
    {
        $names = array_keys($members);
        // The member names are ASCII in the fixture grammar. The comparison is a byte
        // comparison, which matches the code point order for ASCII and agrees with the
        // C# ordinal comparison the fixtures were recorded with.
        usort($names, static fn (string $left, string $right): int => strcmp($left, $right));
        $parts = [];
        foreach ($names as $name) {
            $parts[] = self::writeString((string) $name) . ':' . self::serialize($members[$name]);
        }
        return '{' . implode(',', $parts) . '}';
    }

    /**
     * Writes an array: the element order is preserved and is significant.
     *
     * @param array<int, mixed> $items The elements of the array.
     */
    private static function writeArray(array $items): string
    {
        $parts = [];
        foreach ($items as $item) {
            $parts[] = self::serialize($item);
        }
        return '[' . implode(',', $parts) . ']';
    }

    /**
     * Writes a string with minimal JSON escaping.
     *
     * Only the double quote, the backslash and the C0 control characters are escaped. A control
     * character uses the \u00XX form with lowercase hex digits. Every other character is emitted
     * literally as UTF-8 and no Unicode normalization is applied.
     */
    private static function writeString(string $value): string
    {
        $builder = '"';
        $length = strlen($value);
        for ($index = 0; $index < $length; $index++) {
            $character = $value[$index];
            $code = ord($character);
            switch ($character) {
                case '"':
                    $builder .= '\\"';
                    break;
                case '\\':
                    $builder .= '\\\\';
                    break;
                case "\b":
                    $builder .= '\\b';
                    break;
                case "\f":
                    $builder .= '\\f';
                    break;
                case "\n":
                    $builder .= '\\n';
                    break;
                case "\r":
                    $builder .= '\\r';
                    break;
                case "\t":
                    $builder .= '\\t';
                    break;
                default:
                    if ($code < 0x20) {
                        $builder .= '\\u' . strtolower(str_pad(dechex($code), 4, '0', STR_PAD_LEFT));
                    } else {
                        $builder .= $character;
                    }
                    break;
            }
        }
        return $builder . '"';
    }

    /**
     * Whether the array is a JSON array (a list) rather than a JSON object.
     *
     * @param array<int|string, mixed> $value The decoded value.
     */
    private static function isList(array $value): bool
    {
        if ($value === []) {
            return true;
        }
        return array_keys($value) === range(0, count($value) - 1);
    }
}

/** The canonical form refused the value. */
final class CanonicalFormException extends \RuntimeException
{
}
