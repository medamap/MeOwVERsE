<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Application\Front;

use MeOwVERsE\TowerPhp\Domain\Front\ActorProfile;
use MeOwVERsE\TowerPhp\Domain\Front\IconAddress;
use MeOwVERsE\TowerPhp\Domain\Front\ProjectionBadge;
use MeOwVERsE\TowerPhp\Domain\Repositories\ILedgerRepository;
use MeOwVERsE\TowerPhp\Domain\Repositories\LedgerIdentity;

/**
 * The badges of a ticket (TOWER-M2 design 6.1, 6.2, 6.3 and 6.4).
 *
 * A ticket carries five roles, and every role is read out of the ledger:
 *
 * - the creator is the actor of the newest entry of the kind ticket,
 * - the operator is the `operator` of the payload of that entry (the payload extension of the
 *   design 6.2),
 * - the worker is the `actor` of the `report` object of that payload,
 * - the auditor is the `actor` of the newest verdict of the `verdicts` array of that payload
 *   whose stage is not `final_audit`,
 * - the top auditor is the `actor` of the newest verdict of that array whose stage is
 *   `final_audit` and whose decision is `accept`.
 *
 * The newest entry wins, everywhere: the ledger is append only, and the publish contract is "the
 * newest entry is the current state" (the design 6.1 and the rule of TOWER-7-DISCLOSURE-4).
 *
 * A ticket that carries none of these fields carries no actor for the role: the role is left
 * unset, and the badge of the role is the empty one (the design 6.4). The backward compatibility
 * is the point: a publish that carries no `operator` and no `report` and no `verdicts` is
 * accepted, and its badges are three empty ones beside the creator.
 *
 * The name and the icon of an actor come from the profile of the actor (the design 5.5). An actor
 * that holds no profile carries no name and no icon: the badge falls back to the initial circle
 * of the design 6.4.
 */
final class TicketBadgeService
{
    /** The stage of the verdict that accepts the ticket. */
    private const FINAL_AUDIT_STAGE = 'final_audit';

    /** The decision of the verdict that accepts the ticket. */
    private const ACCEPT_DECISION = 'accept';

    /**
     * @param ActorProfileService $profiles The service of the actor profiles. The badge of an actor
     *                                      carries the name and the icon of its profile (the
     *                                      design 5.5).
     */
    public function __construct(private readonly ActorProfileService $profiles)
    {
    }

    /**
     * The badges of a ticket, in the order the design 6.4 fixes.
     *
     * @param ILedgerRepository $repository The ledger the ticket lives in.
     * @param string $ticketId The identity of the ticket.
     * @param string $repositoryName The name of the repository, for the address of the icons.
     *
     * @return array<int, ProjectionBadge>
     */
    public function badgesOf(
        ILedgerRepository $repository,
        string $ticketId,
        string $repositoryName,
    ): array {
        $identity = $repository->ticketIdentity($ticketId);
        if ($identity === null) {
            return [];
        }
        return $this->badgesOfIdentity($repository, $identity, $repositoryName);
    }

    /**
     * The badges of a ticket, from the merged view of the ticket.
     *
     * @param ILedgerRepository $repository The ledger the ticket lives in.
     * @param LedgerIdentity $identity The merged view of the ticket.
     * @param string $repositoryName The name of the repository, for the address of the icons.
     *
     * @return array<int, ProjectionBadge>
     */
    public function badgesOfIdentity(
        ILedgerRepository $repository,
        LedgerIdentity $identity,
        string $repositoryName,
    ): array {
        $newest = $identity->newest();
        if ($newest === null) {
            return [];
        }
        $payload = $newest->payload;

        $actors = [
            ProjectionBadge::ROLE_CREATOR => $newest->actorId,
            ProjectionBadge::ROLE_OPERATOR => $this->text($payload, 'operator'),
            ProjectionBadge::ROLE_WORKER => $this->actorOfReport($payload),
            ProjectionBadge::ROLE_AUDITOR => $this->actorOfVerdicts($payload, false),
            ProjectionBadge::ROLE_TOP_AUDITOR => $this->actorOfVerdicts($payload, true),
        ];

        $profiles = $this->profilesByIdentity($repository);

        $badges = [];
        foreach (ProjectionBadge::ROLES as $role) {
            $actorId = $actors[$role] ?? null;
            if ($actorId === null || $actorId === '') {
                // The role is unset: the badge is the empty one (the design 6.4).
                $badges[] = new ProjectionBadge($role);
                continue;
            }
            $profile = $profiles[$actorId] ?? null;
            $badges[] = new ProjectionBadge(
                $role,
                $actorId,
                $profile === null ? null : $profile->displayName,
                $profile === null || $profile->iconId === null || $profile->iconId === ''
                    ? null
                    : IconAddress::url($repositoryName, $profile->iconId),
            );
        }
        return $badges;
    }

    /**
     * The actor of the report of the payload, or null when the payload carries no report.
     *
     * The report is the object of the payload of the newest entry of the ticket. It holds the
     * actor that reported, the sequence number of the report and the moment it was submitted at.
     *
     * @param array<string, mixed> $payload The payload of the entry.
     */
    private function actorOfReport(array $payload): ?string
    {
        $report = $payload['report'] ?? null;
        if (!is_array($report)) {
            return null;
        }
        return $this->text($report, 'actor');
    }

    /**
     * The actor of the verdict of the payload, or null when the payload carries no such verdict.
     *
     * The verdicts are the array of the payload of the newest entry of the ticket. Every verdict
     * holds the stage it belongs to, the decision it carries, the actor that decided and the
     * moment it was decided at. The newest verdict of the array wins, and the array is read from
     * its end.
     *
     * The auditor is the newest verdict whose stage is not `final_audit`. The top auditor is the
     * newest verdict whose stage is `final_audit` and whose decision is `accept`.
     *
     * @param array<string, mixed> $payload The payload of the entry.
     * @param bool $final Whether the verdict of the final audit is wanted.
     */
    private function actorOfVerdicts(array $payload, bool $final): ?string
    {
        $verdicts = $payload['verdicts'] ?? null;
        if (!is_array($verdicts)) {
            return null;
        }
        // The newest verdict wins, so the array is walked from its end.
        foreach (array_reverse($verdicts) as $verdict) {
            if (!is_array($verdict)) {
                continue;
            }
            $stage = $this->text($verdict, 'stage');
            if ($final) {
                if ($stage !== self::FINAL_AUDIT_STAGE) {
                    continue;
                }
                if ($this->text($verdict, 'decision') !== self::ACCEPT_DECISION) {
                    continue;
                }
            } elseif ($stage === self::FINAL_AUDIT_STAGE) {
                continue;
            }
            $actor = $this->text($verdict, 'actor');
            if ($actor !== null && $actor !== '') {
                return $actor;
            }
        }
        return null;
    }

    /**
     * The profiles of the actors of the repository, by their complete identity.
     *
     * @param ILedgerRepository $repository The ledger the profiles live in.
     *
     * @return array<string, ActorProfile>
     */
    private function profilesByIdentity(ILedgerRepository $repository): array
    {
        $profiles = [];
        foreach ($this->profiles->profilesOf($repository) as $profile) {
            $profiles[$profile->identity()] = $profile;
        }
        return $profiles;
    }

    /**
     * Reads a text member out of a payload.
     *
     * @param array<string, mixed> $payload The payload.
     * @param string $name The name of the member.
     */
    private function text(array $payload, string $name): ?string
    {
        $value = $payload[$name] ?? null;
        return is_string($value) && $value !== '' ? $value : null;
    }
}
