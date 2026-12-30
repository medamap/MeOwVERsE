<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

/**
 * The context of the rendering of a page of the front (MCT-0029, TOWER-6-THEME;
 * extended by TOWER-8-HEADER, with the viewer).
 *
 * The context carries everything the renderer needs beyond the projection: the options in charge,
 * the state of the consent of the visitor, the address the panel of the options sends its
 * choices to, and the viewer of the page.
 *
 * The viewer is the identity the controller authenticated for the request. It is absent when the
 * visitor is anonymous, and the header draws the sign in alone then.
 *
 * The context holds no rule of the tower. It is a bag of values, and the renderer draws the page
 * through it.
 */
final class FrontRenderContext
{
    /**
     * @param FrontOptions $options The options in charge of the page.
     * @param string $consent The state of the consent of the visitor.
     * @param string $action The address the panel of the options sends its choices to.
     * @param bool $refreshable Whether the page may refresh itself.
     * @param FrontViewer|null $viewer The viewer of the page, or null when the visitor is anonymous.
     */
    public function __construct(
        public readonly FrontOptions $options,
        public readonly string $consent,
        public readonly string $action,
        public readonly bool $refreshable = true,
        public readonly ?FrontViewer $viewer = null,
    ) {
    }

    /**
     * The context of a page that draws the default look.
     *
     * @param string $action The address the panel of the options sends its choices to.
     */
    public static function defaults(string $action): self
    {
        return new self(FrontOptions::defaults(), FrontOptionsCookie::CONSENT_UNKNOWN, $action);
    }

    /**
     * Whether the banner of the consent has to be shown.
     */
    public function showsBanner(): bool
    {
        return $this->consent === FrontOptionsCookie::CONSENT_UNKNOWN;
    }
}
