<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

/**
 * The outcome of the resolution of the display options of a request (MCT-0029, TOWER-6-THEME).
 *
 * The outcome carries three things: the options the page is drawn with, the state of the consent
 * of the visitor, and the cookies the answer has to set.
 *
 * The outcome holds no rule of the tower: it is a value, and the controller decides what to do
 * with it.
 */
final class FrontResolution
{
    /**
     * @param FrontOptions $options The options in charge of the page.
     * @param string $consent The state of the consent: one of the states of FrontOptionsCookie.
     * @param array<int, string> $cookies The values of the Set-Cookie headers of the answer.
     */
    public function __construct(
        public readonly FrontOptions $options,
        public readonly string $consent,
        public readonly array $cookies,
    ) {
    }

    /**
     * Whether the banner of the consent has to be shown.
     */
    public function showsBanner(): bool
    {
        return $this->consent === FrontOptionsCookie::CONSENT_UNKNOWN;
    }

    /**
     * Whether the options are remembered by a cookie.
     */
    public function persists(): bool
    {
        return $this->consent === FrontOptionsCookie::CONSENT_YES;
    }
}
