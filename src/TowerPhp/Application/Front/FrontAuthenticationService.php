<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Front;

use MeOwVERsE\TowerPhp\Domain\Front\FrontAuthProvider;
use MeOwVERsE\TowerPhp\Domain\Front\FrontSignIn;
use MeOwVERsE\TowerPhp\Domain\Front\FrontUser;

/**
 * The authentication of the human front users (spec 5.5).
 *
 * The service asks the provider who the user is and it holds the result. It holds no credential
 * of its own: the tower keeps no password, and the provider decides how a user proves who they
 * are.
 *
 * The machine plane is not affected. The actor tokens of the nodes keep their own authentication
 * path (spec 5.1), so a token that a node presents never authenticates a human front user and a
 * front session never authorises a node.
 */
final class FrontAuthenticationService
{
    public function __construct(private readonly FrontAuthProvider $provider)
    {
    }

    /**
     * Resolves the user behind a credential.
     *
     * @param string|null $credential The credential of the request, as the provider understands it.
     *
     * @return FrontUser|null The identity of the user, or null when the request is anonymous.
     */
    public function authenticate(?string $credential): ?FrontUser
    {
        if ($credential === null || trim($credential) === '') {
            return null;
        }
        return $this->provider->authenticate($credential);
    }

    /**
     * The name of the provider in charge.
     */
    public function providerName(): string
    {
        return $this->provider->name();
    }

    /**
     * Opens a session of a user that presents a user name and a password.
     *
     * The operation belongs to the provider, because the session belongs to the provider. A
     * provider that delegates to an identity provider of a company answers with a redirect
     * instead, and the front follows it (spec 5.5).
     *
     * @param string $userName The name the user logs in with.
     * @param string $password The password of the user.
     *
     * @return FrontSignIn|null The outcome of the sign in, or null when the sign in failed.
     */
    public function signIn(string $userName, string $password): ?FrontSignIn
    {
        return $this->provider->signIn($userName, $password);
    }
}
