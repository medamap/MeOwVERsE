<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

/**
 * The renderer of the front (the scope item 5 of the instruction).
 *
 * The visual design of the front is not decided yet: the boss is choosing between a new design
 * and an extension of the existing progress viewer. The rendering is therefore kept in a thin
 * layer that can be replaced without touching the rules.
 *
 * The renderer holds no rule of the tower. It receives a projection and a title and it returns
 * the document. Every decision about what appears in the front has already been made by the
 * projection, so a new renderer shows the same things in another way.
 */
interface FrontRenderer
{
    /**
     * Renders the front of a target.
     *
     * @param array<string, mixed> $projection The wire form of the projection.
     * @param string $title The title of the document.
     * @param FrontRenderContext|null $context The context of the rendering: the options in charge,
     *                                          the state of the consent and the address of the
     *                                          panel of the options. When it is null the default
     *                                          context is used.
     *
     * @return string The document.
     */
    public function render(array $projection, string $title, ?FrontRenderContext $context = null): string;

    /**
     * The name of the renderer.
     *
     * The name is recorded in the answers of the front, so that the operator can see which
     * renderer is in charge.
     */
    public function name(): string;
}
