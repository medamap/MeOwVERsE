<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Infrastructure\Front;

use MeOwVERsE\TowerPhp\Domain\Front\FrontAuthProvider;
use MeOwVERsE\TowerPhp\Domain\Front\FrontSignIn;
use MeOwVERsE\TowerPhp\Domain\Front\FrontUser;

/**
 * The local account provider of the front authentication (spec 5.5).
 *
 * The provider is the first implementation of the authentication provider boundary. It reads the
 * accounts out of the tower database and resolves the sessions of the front.
 *
 * The provider is replaceable. When a company deploys the tower, an OIDC, SAML or LDAP provider
 * takes its place, and the tower still holds no password: the boundary is the interface
 * FrontAuthProvider, and this class is one implementation of it.
 *
 * The credential the provider understands is the token of a session. The front opens a session
 * with the sign in operation of the front and presents the token of the session afterwards, in
 * the authorization header. The session belongs to the provider, so the tower holds no session
 * handling of its own and a provider that delegates to an identity provider of a company keeps
 * its sessions there.
 */
final class LocalAccountProvider implements FrontAuthProvider
{
    /** The number of seconds a session stays valid. */
    public const SESSION_SECONDS = 43200;

    public function __construct(private readonly LocalAccountStore $store)
    {
    }

    public function name(): string
    {
        return 'local';
    }

    public function authenticate(?string $credential): ?FrontUser
    {
        if ($credential === null || trim($credential) === '') {
            return null;
        }
        $userId = $this->store->userOfSession(trim($credential));
        if ($userId === null) {
            return null;
        }
        foreach ($this->store->all() as $account) {
            if ($account->userId !== $userId) {
                continue;
            }
            return new FrontUser(
                $account->userId,
                $account->displayName,
                $account->role,
                $account->domainIds,
                [],
                $account->stage,
                $account->iconId,
            );
        }
        return null;
    }

    /**
     * Signs a user in and opens a session for it.
     *
     * The operation returns null when the user name or the password is wrong. It is the only
     * place the password of a user is handled, and it does not keep it.
     *
     * @param string $userName The name the user logs in with.
     * @param string $password The password of the user.
     *
     * @return FrontSignIn|null The outcome of the sign in, or null when the sign in failed.
     */
    public function signIn(string $userName, string $password): ?FrontSignIn
    {
        $account = $this->store->find($userName);
        if ($account === null) {
            // A comparison still runs, so that a missing user name and a wrong password take the
            // same time.
            $decoy = new LocalAccount('', '', LocalAccount::hashPassword(''), '', FrontUser::ROLE_VIEWER);
            $decoy->matches($password);
            return null;
        }
        if (!$account->matches($password)) {
            return null;
        }
        return new FrontSignIn($this->store->openSession($account->userId));
    }
}
