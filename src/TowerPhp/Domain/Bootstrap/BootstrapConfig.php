<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Bootstrap;

/**
 * The configuration file of the bootstrap (TOWER-M2 design 2.1).
 *
 * The file is `tower-bootstrap.ini`. It is a plain text file in the ini shape, and it holds no
 * PHP code at all: the settings of the tower are meant to be replaceable, and a file that holds
 * executable code is an attack surface (spec 5.5).
 *
 * The file is read with three keys and no other:
 *
 * - `bootstrap_user` — the user id of the bootstrap credential. The default is `boss`.
 * - `bootstrap_password` — the password of the bootstrap credential. The default is `boss`.
 * - `bootstrap_enabled` — whether the bootstrap credential is enabled. The default is `true`.
 *
 * The shape of the file:
 *
 * - one line is one key, written as `key = value`.
 * - a line that starts with `#` or `;` is a comment.
 * - the spaces around the value are trimmed.
 * - no section is used (`[section]`), so that two keys never collide.
 * - a key the tower does not know is ignored. It is not an error: the file stays forward
 *   compatible with a later version of the tower.
 *
 * The absence of the file is not an error either. The tower holds no bootstrap credential then,
 * and the bootstrap credential of the default (`boss` / `boss`) does NOT start working: a
 * tower that is not configured must not be open (design 2.1 and 8).
 */
final class BootstrapConfig
{
    /** The name of the configuration file of the bootstrap. */
    public const FILE_NAME = 'tower-bootstrap.ini';

    /** The key of the user id of the bootstrap credential. */
    public const KEY_USER = 'bootstrap_user';

    /** The key of the password of the bootstrap credential. */
    public const KEY_PASSWORD = 'bootstrap_password';

    /** The key that turns the bootstrap credential on and off. */
    public const KEY_ENABLED = 'bootstrap_enabled';

    /** The default user id of the bootstrap credential. */
    public const DEFAULT_USER = 'boss';

    /** The default password of the bootstrap credential. */
    public const DEFAULT_PASSWORD = 'boss';

    /** The default of the enabled flag of the bootstrap credential. */
    public const DEFAULT_ENABLED = true;

    /**
     * @param bool $present Whether the configuration file exists.
     * @param string $user The user id of the bootstrap credential.
     * @param string $password The password of the bootstrap credential.
     * @param bool $enabled Whether the bootstrap credential is enabled.
     */
    private function __construct(
        public readonly bool $present,
        public readonly string $user,
        public readonly string $password,
        public readonly bool $enabled,
    ) {
    }

    /**
     * The configuration of a tower that holds no configuration file.
     *
     * The credential of a tower without a file is not the default one: there is no credential at
     * all. The defaults of the file apply to the keys the file does not write.
     */
    public static function absent(): self
    {
        return new self(false, self::DEFAULT_USER, self::DEFAULT_PASSWORD, self::DEFAULT_ENABLED);
    }

    /**
     * Reads the configuration file.
     *
     * A file that cannot be read is treated as an absent file: the tower holds no credential then
     * and the front shows the uninitialized screen. A file that cannot be read is never an
     * enabled credential.
     *
     * @param string $path The path of the configuration file.
     */
    public static function read(string $path): self
    {
        if (!is_file($path) || !is_readable($path)) {
            return self::absent();
        }
        $raw = @file_get_contents($path);
        if ($raw === false) {
            return self::absent();
        }
        return self::parse($raw);
    }

    /**
     * Parses the text of a configuration file.
     *
     * The parsing is the shape of the file and nothing else: no section is used, a comment is a
     * line that starts with `#` or `;`, the spaces around a value are trimmed, and a key the
     * tower does not know is ignored.
     *
     * @param string $raw The text of the file.
     */
    public static function parse(string $raw): self
    {
        $values = self::valuesOf($raw);

        $user = self::DEFAULT_USER;
        if (isset($values[self::KEY_USER])) {
            $user = $values[self::KEY_USER];
        }
        $password = self::DEFAULT_PASSWORD;
        if (isset($values[self::KEY_PASSWORD])) {
            $password = $values[self::KEY_PASSWORD];
        }
        $enabled = self::DEFAULT_ENABLED;
        if (isset($values[self::KEY_ENABLED])) {
            $enabled = self::isEnabledValue($values[self::KEY_ENABLED]);
        }

        return new self(true, $user, $password, $enabled);
    }

    /**
     * Whether the credential of this configuration may be used.
     *
     * A configuration without a file holds no credential at all, and a configuration whose file
     * was turned off holds none either. The state of the tower (whether an administrator was
     * registered already) is not part of this answer: it belongs to the bootstrap service.
     */
    public function holdsCredential(): bool
    {
        return $this->present && $this->enabled;
    }

    /**
     * The values the file writes, keyed by their key.
     *
     * The later line of a key wins, because the file is read as it is written: an operator who
     * writes a key twice means the last one.
     *
     * @param string $raw The text of the file.
     *
     * @return array<string, string>
     */
    private static function valuesOf(string $raw): array
    {
        $values = [];
        $lines = preg_split('/\r\n|\r|\n/', $raw);
        foreach ($lines === false ? [] : $lines as $line) {
            $line = trim($line);
            if ($line === '' || str_starts_with($line, '#') || str_starts_with($line, ';')) {
                continue;
            }
            // A section is not part of the shape of the file. A line that opens one is skipped,
            // and so is a line that holds no separator.
            if (str_starts_with($line, '[')) {
                continue;
            }
            $separator = strpos($line, '=');
            if ($separator === false) {
                continue;
            }
            $key = strtolower(trim(substr($line, 0, $separator)));
            $value = trim(substr($line, $separator + 1));
            if ($key === '') {
                continue;
            }
            $values[$key] = $value;
        }
        return $values;
    }

    /**
     * Whether a value of the enabled key turns the credential on.
     *
     * The flag is written as a word. `1`, `true`, `yes` and `on` turn the credential on, and
     * every other value turns it off. A value that is not understood turns the credential off:
     * the safe side of an unclear setting is the one that opens nothing.
     *
     * @param string $value The value of the key.
     */
    private static function isEnabledValue(string $value): bool
    {
        return in_array(strtolower($value), ['1', 'true', 'yes', 'on'], true);
    }
}
