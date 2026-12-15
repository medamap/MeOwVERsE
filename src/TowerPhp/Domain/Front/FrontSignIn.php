<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Front;

/**
 * The outcome of a sign in of a human front user (spec 5.5).
 *
 * The outcome is either a session the provider opened, or a place the user has to go to sign in
 * with an identity provider of a company. The front answers accordingly.
 *
 * The outcome holds no password. It holds the token of the session, or the address of the
 * identity provider, and the provider decides which of the two it is.
 */
final class FrontSignIn
{
    /**
     * @param string|null $token The token of the session the provider opened.
     * @param string|null $redirectTo The address of the identity provider the user has to go to,
     *                                when the provider delegates the sign in.
     */
    public function __construct(
        public readonly ?string $token = null,
        public readonly ?string $redirectTo = null,
    ) {
    }

    /** Whether the provider opened a session. */
    public function hasSession(): bool
    {
        return $this->token !== null;
    }

    /** Whether the provider delegated the sign in to an identity provider. */
    public function hasRedirect(): bool
    {
        return $this->redirectTo !== null;
    }
}
