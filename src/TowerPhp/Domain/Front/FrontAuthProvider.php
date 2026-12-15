<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Domain\Front;

/**
 * The boundary the front authentication of a human user goes through (spec 5.5).
 *
 * The tower does not know how a user proves who they are. It asks a provider and it receives an
 * identity. The first provider is the local account store; when a company deploys the tower, an
 * OIDC, SAML or LDAP provider replaces it, and the tower still holds no password.
 *
 * The interface is the whole boundary. The provider returns the identity of the user, or null
 * when it cannot vouch for the credential. Everything else, the sessions, the cookies, the
 * redirect to the identity provider, belongs to the provider and not to the tower.
 *
 * The machine plane is not affected by this boundary: the actor tokens of the nodes keep their
 * own path (spec 5.1 and 5.5).
 */
interface FrontAuthProvider
{
    /**
     * Resolves the user behind a credential.
     *
     * The credential is whatever the provider understands: a session cookie, a bearer value, a
     * signed assertion. The tower passes it on as it came.
     *
     * @param string|null $credential The credential of the request.
     *
     * @return FrontUser|null The identity of the user, or null when the credential does not
     *                         identify anybody.
     */
    public function authenticate(?string $credential): ?FrontUser;

    /**
     * The name of the provider.
     *
     * The name is recorded in the answers of the front, so that the operator can see which
     * provider is in charge.
     */
    public function name(): string;

    /**
     * Opens a session of a user that presents a user name and a password.
     *
     * The operation belongs to the provider, because the session belongs to the provider. A
     * provider that delegates to an identity provider of a company does not open a session here:
     * it answers with a redirect to the identity provider instead, and the provider says so.
     *
     * @param string $userName The name the user logs in with.
     * @param string $password The password of the user.
     *
     * @return FrontSignIn|null The outcome of the sign in, or null when the provider does not
     *                           open a session here.
     */
    public function signIn(string $userName, string $password): ?FrontSignIn;
}
