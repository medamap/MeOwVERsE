<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Entries;

/**
 * The reasons a tower rejects an entry.
 *
 * The reason code is the machine readable name of the decision. The codes are fixed by the
 * conformance fixture (push.golden.json, rejection_reasons) and follow the inspection order of
 * the base specification 3.3 with the scope and authority checks of the domain design 4.2.
 */
final class RejectionReason
{
    /** The declared sha256 does not match the canonical form of the payload. */
    public const HASH_MISMATCH = 'hash_mismatch';
    /** An entry with the same id exists but carries a different sha256. */
    public const ID_CONFLICT = 'id_conflict';
    /** The domain of the entry is outside the writing scope of the issuing node. */
    public const OUT_OF_SCOPE = 'out_of_scope';
    /** The repository is not the authority for the domain of the entry. */
    public const NOT_AUTHORITATIVE = 'not_authoritative';
    /** A child domain slug or a milestone slug collides with an existing name. */
    public const NAME_CONFLICT = 'name_conflict';
    /** The expected version does not match the current version of the target ticket. */
    public const VERSION_MISMATCH = 'version_mismatch';
    /** A state transition entry carries no expected version at all. */
    public const MISSING_EXPECTED_VERSION = 'missing_expected_version';
    /** The domain is frozen for a transfer. */
    public const DOMAIN_FROZEN = 'domain_frozen';
    /** The domain was delegated and its authority is another repository. */
    public const MOUNTED_ELSEWHERE = 'mounted_elsewhere';
    /** The report carries a claim epoch older than the current epoch of the queue item. */
    public const STALE_CLAIM_EPOCH = 'stale_claim_epoch';
    /** The entry itself is malformed. */
    public const INVALID_ENTRY = 'invalid_entry';
    /** The actor may not perform the operation the entry asks for. */
    public const PERMISSION_DENIED = 'permission_denied';

    /**
     * The reasons that name the repository that holds the authority.
     *
     * @return array<int, string>
     */
    public static function namingAuthority(): array
    {
        return [self::NOT_AUTHORITATIVE, self::MOUNTED_ELSEWHERE];
    }
}
