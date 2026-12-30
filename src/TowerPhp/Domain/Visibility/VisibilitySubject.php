<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Visibility;

/**
 * The subject of a visibility rule (spec 9.3).
 *
 * The subject is a domain path, a milestone, a label or an individual ticket. The value of the
 * rule is public or private.
 */
final class VisibilitySubject
{
    public const TYPE_TICKET = 'ticket';
    public const TYPE_LABEL = 'label';
    public const TYPE_MILESTONE = 'milestone';
    public const TYPE_DOMAIN = 'domain';

    /**
     * @param string $type The kind of the subject.
     * @param string $value The identity of the subject.
     */
    public function __construct(
        public readonly string $type,
        public readonly string $value,
    ) {
    }
}
