<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Front;

/**
 * The projection of one target of the front (spec 9.1).
 *
 * The projection is the read model the front reads. It is built from the same reading face of
 * the tower as the full view, so that there is no path from the raw ledger to the unauthenticated
 * front (spec 9.1: the tower never opens a path from the raw entries to the unauthenticated side).
 *
 * The projection holds three things: the nodes of the domain tree below the target, the
 * milestones below the target, and the items of the work. Which of them appear is decided by the
 * visibility rules: the unauthenticated projection holds only what the rules publish, and the
 * authenticated projection holds everything.
 */
final class Projection
{
    /**
     * @param FrontTarget $target The target the projection was built for.
     * @param ProjectionNode[] $nodes The nodes of the domain tree below the target.
     * @param ProjectionMilestone[] $milestones The milestones below the target.
     * @param ProjectionItem[] $items The items of the work below the target.
     * @param bool $complete Whether the projection is the full view. It is false for the
     *                        unauthenticated projection, which is cut by the visibility rules.
     */
    public function __construct(
        public readonly FrontTarget $target,
        public readonly array $nodes,
        public readonly array $milestones,
        public readonly array $items,
        public readonly bool $complete = false,
    ) {
    }

    /**
     * The wire form of the projection.
     *
     * @return array<string, mixed>
     */
    public function toWire(): array
    {
        return [
            'repository' => $this->target->repository,
            'target' => [
                'kind' => $this->target->kind,
                'path' => $this->target->relativePath(),
                'domain_id' => $this->target->domainId,
                'domain_path' => $this->target->domainPath,
                'milestone' => $this->target->milestoneSlug,
            ],
            'complete' => $this->complete,
            'domains' => array_map(
                static fn (ProjectionNode $node): array => $node->toWire(),
                $this->nodes
            ),
            'milestones' => array_map(
                static fn (ProjectionMilestone $milestone): array => $milestone->toWire(),
                $this->milestones
            ),
            'items' => array_map(
                static fn (ProjectionItem $item): array => $item->toWire(),
                $this->items
            ),
        ];
    }
}
