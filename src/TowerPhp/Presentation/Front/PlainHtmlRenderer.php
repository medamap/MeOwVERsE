<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

use MeOwVERsE\TowerPhp\Domain\Visibility\DisclosureLevel;

/**
 * The HTML renderer of the front (the scope item 5 of the instruction).
 *
 * The renderer draws the projection as a designed document. It is the visual front of the tower:
 * the page tells the STORY of the progress of the repository, feature by feature, and not only
 * the counts and the percentages (spec 9.5).
 *
 * The information architecture of the front is the one the boss approved on 2026-12-15:
 *
 * - the top of the repository holds the TOTAL OVERVIEW and the MILESTONE INDEX. It does not dump
 *   the tickets: the front is a map, not a list,
 * - a domain holds its own shape: the subdomains below it, the milestones under it and the
 *   totals of the whole subtree,
 * - a milestone holds the summary of its work and the tickets of the milestone, grouped in the
 *   four chapters of the status groups,
 * - a ticket holds its own state and the history of its entries.
 *
 * The story is told in four movements:
 *
 * - the header names the repository and the shape of it,
 * - the story strip tells in one sentence where the work stands,
 * - the domains show the shape of the tree the work hangs on,
 * - the milestone chapters tell, one by one, what each part of the work is doing now: the
 *   tickets that are done, the ones that are moving and the ones that are still ahead.
 *
 * The renderer holds no rule of the tower. What it draws is decided by the projection: the same
 * projection always produces the same document, and a projection that cuts a ticket away does not
 * leave a trace of it in the page.
 *
 * The renderer is replaceable. A new design implements FrontRenderer and takes the place of this
 * one in the composition root; the rules of the tower do not change.
 */
final class PlainHtmlRenderer implements FrontRenderer
{
    /** The name the renderer is recorded under in the answers of the front. */
    public const NAME = 'story-html';

    /** @var FrontThemes The registry of the themes of the front. */
    private readonly FrontThemes $themes;

    /** @var FrontOptionsPanel The panel of the display options. */
    private readonly FrontOptionsPanel $panel;

    /**
     * @param FrontThemes|null $themes The registry of the themes. When it is null the registry
     *                                 next to the class is used.
     * @param FrontOptionsPanel|null $panel The panel of the display options.
     */
    public function __construct(?FrontThemes $themes = null, ?FrontOptionsPanel $panel = null)
    {
        $this->themes = $themes ?? new FrontThemes();
        $this->panel = $panel ?? new FrontOptionsPanel();
    }

    /** The Japanese label of every status the projection may carry. */
    private const STATUS_LABELS = [
        'new' => '未着手',
        'ready' => '着手可',
        'in_progress' => '進行中',
        'processed' => '確認待ち',
        'in_review' => '監査中',
        'accepted' => '完了',
        'failed' => '失敗',
        'rejected' => '差し戻し',
        'interrupted' => '中断',
        'on_hold' => '保留',
        'cancelled' => '中止',
    ];

    /** The statuses of the tickets that are moving. */
    private const IN_PROGRESS_STATES = ['in_progress', 'in_review', 'processed'];

    /** The statuses of the tickets that are still ahead. */
    private const UPCOMING_STATES = ['new', 'ready', 'on_hold'];

    /** The four status groups of the front, in the order the chapters of a milestone use. */
    private const GROUPS = [
        ['group' => 'moving', 'heading' => '進行中'],
        ['group' => 'ahead', 'heading' => 'これから'],
        ['group' => 'done', 'heading' => '完了'],
        ['group' => 'ended', 'heading' => '終わったもの'],
    ];

    public function name(): string
    {
        return self::NAME;
    }

    public function render(array $projection, string $title, ?FrontRenderContext $context = null): string
    {
        $repository = (string) ($projection['repository'] ?? '');
        $complete = (bool) ($projection['complete'] ?? false);
        $target = is_array($projection['target'] ?? null) ? $projection['target'] : [];
        $domains = self::listOf($projection['domains'] ?? null);
        $milestones = self::listOf($projection['milestones'] ?? null);
        $items = self::listOf($projection['items'] ?? null);
        $unassigned = self::listOf($projection['unassigned'] ?? null);
        $history = self::listOf($projection['history'] ?? null);
        $kind = (string) ($target['kind'] ?? '');
        $totals = is_array($projection['totals'] ?? null) ? $projection['totals'] : [];
        $level = self::levelOf($target);

        $context = $context ?? FrontRenderContext::defaults('/' . $repository . '.mewmew');
        $theme = $this->themes->find($context->options->theme);

        $lines = [];
        $lines[] = '<!DOCTYPE html>';
        $lines[] = '<html lang="ja" data-theme="' . self::escape($theme->slug) . '">';
        $lines[] = '<head>';
        $lines[] = '<meta charset="utf-8">';
        $lines[] = '<meta name="viewport" content="width=device-width, initial-scale=1">';
        $lines[] = '<title>' . self::escape($title) . '</title>';
        $lines[] = '<style>' . FrontStyles::sheetWithOptions($theme, $context->options) . '</style>';
        $lines[] = '</head>';
        $lines[] = '<body>';
        $lines[] = '<div class="page" data-level="' . self::escape($level->name) . '">';

        $lines = array_merge($lines, $this->headerBand($repository, $complete, $domains, $milestones, $context->viewer));

        if ($kind === 'ticket') {
            $lines = array_merge($lines, self::ticketPage($repository, $target, $milestones, $domains, $items, $history, $totals));
        } elseif ($kind === 'milestone') {
            $lines = array_merge($lines, self::milestonePage($repository, $target, $milestones, $domains, $items, $totals));
        } elseif ($kind === 'domain') {
            $lines = array_merge($lines, self::domainPage($repository, $target, $domains, $milestones, $items, $totals, $unassigned));
        } else {
            $lines = array_merge($lines, self::repositoryPage($repository, $target, $domains, $milestones, $items, $totals, $unassigned));
        }

        $lines = array_merge($lines, $this->panel->render($this->themes, $context->options, $context->action));

        if ($context->showsBanner()) {
            $lines = array_merge($lines, $this->panel->consentBanner($context->action));
        }

        $lines = array_merge($lines, $this->footerBand($repository));

        $lines[] = '</div>';
        $lines = array_merge($lines, $this->panel->refreshScript($context->options));
        $lines[] = '</body>';
        $lines[] = '</html>';

        return implode("\n", $lines) . "\n";
    }

    /**
     * The header band of the page.
     *
     * @param string $repository The name of the repository.
     * @param bool $complete Whether the view is the complete one.
     * @param array<int, array<string, mixed>> $domains The domains of the projection.
     * @param array<int, array<string, mixed>> $milestones The milestones of the projection.
     * @param FrontViewer|null $viewer The viewer of the page, or null when the visitor is anonymous.
     *
     * @return array<int, string>
     */
    private function headerBand(
        string $repository,
        bool $complete,
        array $domains,
        array $milestones,
        ?FrontViewer $viewer = null,
    ): array {
        return self::header($repository, $complete, $domains, $milestones, $viewer);
    }

    /**
     * The footer band of the page.
     *
     * @param string $repository The name of the repository.
     *
     * @return array<int, string>
     */
    private function footerBand(string $repository): array
    {
        return [
            '<footer class="footer">',
            '<p class="footer-line"><span class="footer-brand">MeOwVERsE Tower</span>'
                . '<span class="footer-repository">' . self::escape($repository . '.mewmew') . '</span></p>',
            '</footer>',
        ];
    }

    /**
     * The header band of the page.
     *
     * The band names the repository, says whether the page is the public cut or the complete
     * view, and describes the shape of the repository in one line.
     *
     * The logo of the tower is a link to the top of the repository, and the band carries the
     * account of the visitor at its right: the sign in for an anonymous visitor, the sign out and
     * the avatar of the viewer for a signed in one.
     *
     * @param array<int, array<string, mixed>> $domains The domains of the projection.
     * @param array<int, array<string, mixed>> $milestones The milestones of the projection.
     * @param FrontViewer|null $viewer The viewer of the page, or null when the visitor is anonymous.
     *
     * @return array<int, string>
     */
    private static function header(
        string $repository,
        bool $complete,
        array $domains,
        array $milestones,
        ?FrontViewer $viewer = null,
    ): array {
        $lines = [];
        $lines[] = '<header class="header">';
        $lines[] = '<div class="header-main">';
        $lines = array_merge($lines, FrontHeader::logo($repository));
        $lines[] = '<div class="header-text">';
        $lines[] = '<h1 class="header-title">' . self::escape($repository . '.mewmew') . '</h1>';
        $lines[] = '<span class="badge badge-' . ($complete ? 'full' : 'public') . '">'
            . ($complete ? '認証ビュー' : '公開ビュー') . '</span>';
        $lines[] = '</div>';
        $lines = array_merge($lines, FrontHeader::account($repository, $viewer));
        $lines[] = '</div>';
        $lines[] = '<p class="header-subtitle">'
            . 'ドメイン ' . count($domains) . ' 件 · マイルストーン ' . count($milestones) . ' 件'
            . '</p>';
        $lines[] = '<div class="header-rule"></div>';
        $lines[] = '</header>';
        return $lines;
    }

    /**
     * The top of the repository: the total overview and the index of the milestones.
     *
     * The top of the repository is a map of the work, not the work itself: it holds the totals,
     * the shape of the tree and one card per milestone, and it does not dump the tickets.
     *
     * The tickets that carry no milestone are held by their own section, because they belong to
     * no milestone card (TOWER-8-UNASSIGNED).
     *
     * @param string $repository The name of the repository.
     * @param array<string, mixed> $target The target of the projection.
     * @param array<int, array<string, mixed>> $domains The domains of the projection.
     * @param array<int, array<string, mixed>> $milestones The milestones of the projection.
     * @param array<int, array<string, mixed>> $items The items of the projection.
     * @param array<string, mixed> $totals The aggregates of the subtree of the target.
     * @param array<int, array<string, mixed>> $unassigned The items that carry no milestone.
     *
     * @return array<int, string>
     */
    private static function repositoryPage(
        string $repository,
        array $target,
        array $domains,
        array $milestones,
        array $items,
        array $totals,
        array $unassigned = [],
    ): array {
        $level = self::levelOf($target);
        $lines = [];

        $lines = array_merge($lines, self::breadcrumbs($repository, []));

        $lines = array_merge($lines, self::overviewSection($items, $totals, $level));
        if ($level->showsLists()) {
            $lines = array_merge($lines, self::milestoneIndex($repository, $milestones, $items, $totals));
            $lines = array_merge($lines, self::unassignedSection($repository, $unassigned));
            $lines = array_merge($lines, self::rootDomains($repository, $domains, $items, $totals));
        } elseif ($level->showsRates()) {
            // The stage 2 sees the rates and the rates of every milestone, and no card and no
            // list (TOWER-11-DISCLOSURE-STAGES design 6.5). The cards carry the name of the
            // milestone, and the stage 2 names no node, so the rates come out of the aggregates
            // instead. The section reuses the CSS of the cards of the milestones, and it is no
            // new visual language.
            $lines = array_merge($lines, self::milestoneRates($totals));
        }

        return $lines;
    }

    /**
     * The rates of every milestone, without the cards.
     *
     * The section is the section of the milestones of the repository, without the cards: the
     * cards carry the name of the milestone, and the stage 2 sees the rates only. The section
     * reuses the CSS of the cards of the milestones, and it is no new visual language
     * (TOWER-11-DISCLOSURE-STAGES design 6.5 and the decision D-10).
     *
     * @param array<string, mixed> $totals The aggregates of the subtree of the target.
     *
     * @return array<int, string>
     */
    private static function milestoneRates(array $totals): array
    {
        $byMilestone = self::groupOfTotals($totals, 'by_milestone');
        if ($byMilestone === []) {
            return [];
        }

        $lines = [];
        $lines[] = '<section class="index" data-index="milestone-rates">';
        $lines[] = '<h2 class="section-heading">マイルストーンの進捗</h2>';
        $lines[] = '<div class="index-grid">';
        foreach ($byMilestone as $slug => $aggregate) {
            if (!is_array($aggregate)) {
                continue;
            }
            $total = (int) ($aggregate['total'] ?? 0);
            $cancelled = (int) ($aggregate['cancelled'] ?? 0);
            $living = $total - $cancelled;
            $accepted = (int) ($aggregate['completed'] ?? 0);
            $percent = $living > 0 ? (int) floor($accepted * 100 / $living) : 0;

            $lines[] = '<article class="index-card" data-slug="' . self::escape((string) $slug) . '">';
            $lines[] = '<header class="index-card-head">';
            $lines[] = '<h3 class="index-card-title">' . self::escape((string) $slug) . '</h3>';
            $lines[] = '<span class="chapter-slug">' . self::escape((string) $slug) . '</span>';
            $lines[] = '</header>';
            $lines[] = '<div class="chapter-progress">';
            $lines[] = '<div class="bar"><div class="bar-fill" style="width:' . $percent . '%"></div></div>';
            $lines[] = '<span class="bar-label">' . $percent . '%</span>';
            $lines[] = '</div>';
            $lines[] = '<ul class="vitals">';
            $lines[] = '<li class="vital" data-vital="total">'
                . '<span class="vital-name">チケット</span>'
                . '<span class="vital-value">' . $total . '</span></li>';
            $lines[] = '<li class="vital" data-vital="completed">'
                . '<span class="vital-name">完了</span>'
                . '<span class="vital-value">' . $accepted . '</span></li>';
            $lines[] = '<li class="vital" data-vital="cancelled">'
                . '<span class="vital-name">中止</span>'
                . '<span class="vital-value">' . $cancelled . '</span></li>';
            $lines[] = '</ul>';
            $lines[] = '</article>';
        }
        $lines[] = '</div>';
        $lines[] = '</section>';
        return $lines;
    }

    /**
     * The section of the tickets that carry no milestone (TOWER-8-UNASSIGNED).
     *
     * The section appears only when at least one visible milestone-less ticket exists. The rows
     * have the same shape as the rows of a milestone list: the identity, the title, the state chip
     * and the labels. Every row links to the root address of its ticket, because a ticket that
     * carries no milestone is addressed by the root address alone.
     *
     * @param string $repository The name of the repository.
     * @param array<int, array<string, mixed>> $unassigned The items that carry no milestone.
     *
     * @return array<int, string>
     */
    private static function unassignedSection(string $repository, array $unassigned): array
    {
        if ($unassigned === []) {
            return [];
        }

        $lines = [];
        $lines[] = '<section class="chapters" data-section="unassigned">';
        $lines[] = '<h2 class="section-heading">マイルストーン未割当</h2>';
        $lines[] = '<ul class="tickets">';
        foreach ($unassigned as $ticket) {
            $lines = array_merge($lines, self::ticketRow($repository, $ticket));
        }
        $lines[] = '</ul>';
        $lines[] = '</section>';
        return $lines;
    }

    /**
     * The TOTAL OVERVIEW of the repository.
     *
     * The section holds the number of the tickets, the counts of the four groups, the counts of
     * every status, the progress of the whole work and the story of the repository.
     *
     * The disclosure level decides how much of the overview the page shows (the boss ruling of
     * 2026-12-15):
     *
     * - at `full_closed` the page shows the vitals only: the total, the completed and the
     *   cancelled counts. No rate, no list and no text,
     * - at `progress_open` the page adds the rate (the percent and the bar),
     * - at `summary_open` and above the page is the overview as it has always been.
     *
     * @param array<int, array<string, mixed>> $items The items of the projection.
     * @param array<string, mixed> $totals The aggregates of the subtree of the target.
     * @param DisclosureLevel $level The disclosure level of the target.
     *
     * @return array<int, string>
     */
    private static function overviewSection(array $items, array $totals, DisclosureLevel $level): array
    {
        $counts = self::countsByStatus($items);
        $groups = self::countsByGroup($items);
        $total = self::totalOf($totals, $items);
        $cancelled = self::cancelledOf($totals, $items);
        $living = $total - $cancelled;
        $accepted = self::completedOf($totals, $items);
        $percent = $living > 0 ? (int) floor($accepted * 100 / $living) : 0;

        $lines = [];
        $lines[] = '<section class="overview" data-overview="totals">';
        $lines[] = '<h2 class="section-heading">全体</h2>';

        $lines[] = '<div class="overview-head">';
        $lines[] = '<p class="overview-total"><span class="overview-number">' . $total . '</span>'
            . '<span class="overview-unit">件のチケット</span></p>';
        // The clear rate is part of the vitals (TOWER-11-DISCLOSURE-STAGES design 6.5): the
        // anonymous viewer sees the total and the clear rate, and nothing else. The rate is
        // therefore shown at every level, and not only at `progress_open` and above.
        $lines[] = '<div class="chapter-progress">';
        $lines[] = '<div class="bar"><div class="bar-fill" style="width:' . $percent . '%"></div></div>';
        $lines[] = '<span class="bar-label">' . $percent . '%</span>';
        $lines[] = '</div>';
        $lines[] = '</div>';

        if (!$level->showsLists()) {
            // The vitals only: the total, the completed count and the cancelled count. No list of
            // groups, no list of statuses and no text.
            $lines[] = '<ul class="vitals">';
            $lines[] = '<li class="vital" data-vital="completed">'
                . '<span class="vital-name">完了</span>'
                . '<span class="vital-value">' . $accepted . '</span></li>';
            $lines[] = '<li class="vital" data-vital="cancelled">'
                . '<span class="vital-name">中止</span>'
                . '<span class="vital-value">' . $cancelled . '</span></li>';
            $lines[] = '</ul>';
            $lines[] = '</section>';
            return $lines;
        }

        $lines[] = '<ul class="group-counts">';
        foreach (self::GROUPS as $group) {
            $key = $group['group'];
            $lines[] = '<li class="group-count" data-group="' . self::escape($key) . '">'
                . '<span class="group-count-name">' . self::escape($group['heading']) . '</span>'
                . '<span class="group-count-value">' . ($groups[$key] ?? 0) . '</span></li>';
        }
        $lines[] = '</ul>';

        if ($counts !== []) {
            $lines[] = '<ul class="status-counts">';
            foreach (self::STATUS_LABELS as $status => $label) {
                if (!isset($counts[$status])) {
                    continue;
                }
                $lines[] = '<li class="status-count" data-status="' . self::escape($status) . '">'
                    . '<span class="status-count-label">' . self::escape($label) . '</span>'
                    . '<span class="status-count-value">' . $counts[$status] . '</span></li>';
            }
            $lines[] = '</ul>';
        }

        $lines[] = '<p class="story-text">' . self::escape(self::storyOf($items, $totals)) . '</p>';
        $lines[] = '</section>';
        return $lines;
    }

    /**
     * The MILESTONE INDEX of the repository: one card per milestone.
     *
     * @param string $repository The name of the repository.
     * @param array<int, array<string, mixed>> $milestones The milestones of the projection.
     * @param array<int, array<string, mixed>> $items The items of the projection.
     * @param array<string, mixed> $totals The aggregates of the subtree of the target.
     *
     * @return array<int, string>
     */
    private static function milestoneIndex(
        string $repository,
        array $milestones,
        array $items,
        array $totals,
    ): array {
        if ($milestones === []) {
            return [];
        }

        $byMilestone = self::groupByMilestone($items);
        $totalsByMilestone = self::groupOfTotals($totals, 'by_milestone');

        $lines = [];
        $lines[] = '<section class="index" data-index="milestones">';
        $lines[] = '<h2 class="section-heading">マイルストーン</h2>';
        $lines[] = '<div class="index-grid">';
        foreach ($milestones as $milestone) {
            $slug = (string) ($milestone['slug'] ?? '');
            $tickets = $byMilestone[$slug] ?? [];
            $aggregate = is_array($totalsByMilestone[$slug] ?? null) ? $totalsByMilestone[$slug] : [];
            $total = self::totalOf($aggregate, $tickets);
            $cancelled = self::cancelledOf($aggregate, $tickets);
            $living = $total - $cancelled;
            $accepted = self::completedOf($aggregate, $tickets);
            $percent = $living > 0 ? (int) floor($accepted * 100 / $living) : 0;
            $groups = self::countsByGroup($tickets);

            $domainPath = self::domainPathOfMilestone($milestone);
            $link = self::milestoneUrl($repository, $domainPath, $slug);

            // The level of the milestone decides how much of it the card shows. A milestone
            // whose level is below `summary_open` contributes the vitals only.
            $milestoneLevel = self::levelOf($milestone);

            $lines[] = '<article class="index-card" data-slug="' . self::escape($slug) . '">';
            $lines[] = '<header class="index-card-head">';
            $lines[] = '<h3 class="index-card-title">'
                . '<a class="index-card-link" href="' . self::escape($link) . '">'
                . self::escape(self::milestoneTitle($milestone)) . '</a></h3>';
            $lines[] = '<span class="chapter-slug">' . self::escape($slug) . '</span>';
            $lines[] = '</header>';
            if ($milestoneLevel->showsLists()) {
                $lines[] = '<p class="index-card-name">'
                    . self::escape((string) ($milestone['display_name'] ?? $slug)) . '</p>';
            }
            if ($milestoneLevel->showsRates()) {
                $lines[] = '<div class="chapter-progress">';
                $lines[] = '<div class="bar"><div class="bar-fill" style="width:' . $percent . '%"></div></div>';
                $lines[] = '<span class="bar-label">' . $percent . '%</span>';
                $lines[] = '</div>';
            }
            if ($milestoneLevel->showsLists()) {
                $lines[] = '<ul class="group-counts">';
                foreach (self::GROUPS as $group) {
                    $key = $group['group'];
                    $lines[] = '<li class="group-count" data-group="' . self::escape($key) . '">'
                        . '<span class="group-count-name">' . self::escape($group['heading']) . '</span>'
                        . '<span class="group-count-value">' . ($groups[$key] ?? 0) . '</span></li>';
                }
                $lines[] = '</ul>';
                $lines[] = '<p class="chapter-story">' . self::escape(self::storyOf($tickets, $aggregate)) . '</p>';
            } else {
                $lines[] = '<ul class="vitals">';
                $lines[] = '<li class="vital" data-vital="total">'
                    . '<span class="vital-name">チケット</span>'
                    . '<span class="vital-value">' . $total . '</span></li>';
                $lines[] = '<li class="vital" data-vital="completed">'
                    . '<span class="vital-name">完了</span>'
                    . '<span class="vital-value">' . $accepted . '</span></li>';
                $lines[] = '<li class="vital" data-vital="cancelled">'
                    . '<span class="vital-name">中止</span>'
                    . '<span class="vital-value">' . $cancelled . '</span></li>';
                $lines[] = '</ul>';
            }
            $lines[] = '<p class="index-card-link-line"><a class="index-card-more" href="'
                . self::escape($link) . '">マイルストーンを開く</a></p>';
            $lines[] = '</article>';
        }
        $lines[] = '</div>';
        $lines[] = '</section>';
        return $lines;
    }

    /**
     * The child domains of the root, with their totals.
     *
     * @param string $repository The name of the repository.
     * @param array<int, array<string, mixed>> $domains The domains of the projection.
     * @param array<int, array<string, mixed>> $items The items of the projection.
     * @param array<string, mixed> $totals The aggregates of the subtree of the target.
     *
     * @return array<int, string>
     */
    private static function rootDomains(
        string $repository,
        array $domains,
        array $items,
        array $totals,
    ): array {
        $shown = [];
        foreach ($domains as $domain) {
            $path = (string) ($domain['path'] ?? '');
            if ($path === '' || str_contains($path, '/')) {
                // The root of the tree is the repository itself, and a domain of a domain is
                // shown on the page of its own domain.
                continue;
            }
            $shown[] = $domain;
        }
        if ($shown === []) {
            return [];
        }

        $totalsByDomain = self::groupOfTotals($totals, 'by_domain');

        $lines = [];
        $lines[] = '<section class="index" data-index="domains">';
        $lines[] = '<h2 class="section-heading">ドメイン</h2>';
        $lines[] = '<ul class="domain-grid">';
        foreach ($shown as $domain) {
            $path = (string) ($domain['path'] ?? '');
            $name = (string) ($domain['display_name'] ?? $domain['slug'] ?? '');
            $aggregate = is_array($totalsByDomain[$path] ?? null) ? $totalsByDomain[$path] : [];
            $total = self::totalOf($aggregate, self::ticketsOfDomain($items, $path));
            $state = (string) ($domain['state'] ?? '');
            $mount = $domain['mount_repository'] ?? null;
            $domainLevel = self::levelOf($domain);

            $lines[] = '<li class="domain-card" data-path="' . self::escape($path) . '">';
            if ($domainLevel->showsLists()) {
                $lines[] = '<p class="domain-name"><a class="domain-link" href="'
                    . self::escape(self::domainUrl($repository, $path)) . '">' . self::escape($name) . '</a></p>';
                $lines[] = '<p class="domain-path">' . self::escape($path) . '</p>';
            }
            if ($state !== '' && $domainLevel->showsLists()) {
                $lines[] = '<p class="domain-state">' . self::escape(self::domainStateLabel($state)) . '</p>';
            }
            if (is_string($mount) && $mount !== '' && $domainLevel->showsLists()) {
                // A delegated domain shows the reference to the destination of the transfer. The
                // front does not follow the mount: that is the work of TOWER-M2.
                $lines[] = '<p class="domain-mount">委譲先 ' . self::escape($mount) . '</p>';
            }
            $lines[] = '<p class="domain-total">チケット ' . $total . ' 件</p>';
            $lines[] = '</li>';
        }
        $lines[] = '</ul>';
        $lines[] = '</section>';
        return $lines;
    }

    /**
     * The page of a domain.
     *
     * The domain page and the repository top aggregate the same way: a subtree whose level is
     * `full_closed` contributes the vitals only (the boss ruling of 2026-12-15).
     *
     * The root domain holds the section of the tickets that carry no milestone, the same way the
     * top of the repository does (TOWER-8-UNASSIGNED).
     *
     * @param string $repository The name of the repository.
     * @param array<string, mixed> $target The target of the projection.
     * @param array<int, array<string, mixed>> $domains The domains of the projection.
     * @param array<int, array<string, mixed>> $milestones The milestones of the projection.
     * @param array<int, array<string, mixed>> $items The items of the projection.
     * @param array<string, mixed> $totals The aggregates of the subtree of the target.
     * @param array<int, array<string, mixed>> $unassigned The items that carry no milestone.
     *
     * @return array<int, string>
     */
    private static function domainPage(
        string $repository,
        array $target,
        array $domains,
        array $milestones,
        array $items,
        array $totals,
        array $unassigned = [],
    ): array {
        $domainPath = (string) ($target['domain_path'] ?? '');
        $level = self::levelOf($target);
        $lines = [];

        $lines = array_merge($lines, self::breadcrumbs($repository, self::domainChain($domainPath)));

        $lines[] = '<header class="section-head">';
        $lines[] = '<h2 class="section-title">'
            . self::escape(self::domainName($domains, $domainPath)) . '</h2>';
        $lines[] = '<span class="chapter-slug">' . self::escape($domainPath) . '</span>';
        $lines[] = '</header>';

        if ($level->showsLists()) {
            $lines = array_merge($lines, self::subdomainSection($repository, $domains, $items, $totals, $domainPath));
        }
        $lines = array_merge($lines, self::overviewSection($items, $totals, $level));
        if ($level->showsLists()) {
            $lines = array_merge($lines, self::milestoneIndex($repository, $milestones, $items, $totals));
            $lines = array_merge($lines, self::unassignedSection($repository, $unassigned));
        } elseif ($level->showsRates()) {
            // The stage 2 sees the rates of every milestone and no card and no list
            // (TOWER-11-DISCLOSURE-STAGES design 6.5).
            $lines = array_merge($lines, self::milestoneRates($totals));
        }

        return $lines;
    }

    /**
     * The subdomains of a domain, with their totals.
     *
     * @param string $repository The name of the repository.
     * @param array<int, array<string, mixed>> $domains The domains of the projection.
     * @param array<int, array<string, mixed>> $items The items of the projection.
     * @param array<string, mixed> $totals The aggregates of the subtree of the target.
     * @param string $domainPath The slug path of the domain.
     *
     * @return array<int, string>
     */
    private static function subdomainSection(
        string $repository,
        array $domains,
        array $items,
        array $totals,
        string $domainPath,
    ): array {
        $shown = [];
        foreach ($domains as $domain) {
            $path = (string) ($domain['path'] ?? '');
            if ($path === '' || !str_starts_with($path, $domainPath . '/')) {
                continue;
            }
            // Only the direct children are listed here. The deeper ones are listed on the page of
            // their own domain.
            if (substr_count($path, '/') !== substr_count($domainPath, '/') + 1) {
                continue;
            }
            $shown[] = $domain;
        }
        if ($shown === []) {
            return [];
        }

        $totalsByDomain = self::groupOfTotals($totals, 'by_domain');

        $lines = [];
        $lines[] = '<section class="index" data-index="subdomains">';
        $lines[] = '<h3 class="section-heading">配下のドメイン</h3>';
        $lines[] = '<ul class="domain-grid">';
        foreach ($shown as $domain) {
            $path = (string) ($domain['path'] ?? '');
            $name = (string) ($domain['display_name'] ?? $domain['slug'] ?? '');
            $aggregate = is_array($totalsByDomain[$path] ?? null) ? $totalsByDomain[$path] : [];
            $total = self::totalOf($aggregate, self::ticketsOfDomain($items, $path));
            $domainLevel = self::levelOf($domain);

            $lines[] = '<li class="domain-card" data-path="' . self::escape($path) . '">';
            if ($domainLevel->showsLists()) {
                $lines[] = '<p class="domain-name"><a class="domain-link" href="'
                    . self::escape(self::domainUrl($repository, $path)) . '">' . self::escape($name) . '</a></p>';
                $lines[] = '<p class="domain-path">' . self::escape($path) . '</p>';
            }
            $lines[] = '<p class="domain-total">チケット ' . $total . ' 件</p>';
            $lines[] = '</li>';
        }
        $lines[] = '</ul>';
        $lines[] = '</section>';
        return $lines;
    }

    /**
     * The page of a milestone.
     *
     * The level of the milestone decides how much of it the page shows (the boss ruling of
     * 2026-12-15):
     *
     * - at `full_closed` the page holds the header and the vitals only,
     * - at `progress_open` the page adds the progress rate and the bar, and the story strip
     *   without the ticket rows,
     * - at `summary_open` the page is the page of the milestone as it has always been,
     * - at `full_open` an authenticated viewer also sees the progress note (所感).
     *
     * @param string $repository The name of the repository.
     * @param array<string, mixed> $target The target of the projection.
     * @param array<int, array<string, mixed>> $milestones The milestones of the projection.
     * @param array<int, array<string, mixed>> $domains The domains of the projection.
     * @param array<int, array<string, mixed>> $items The items of the projection.
     * @param array<string, mixed> $totals The aggregates of the subtree of the target.
     *
     * @return array<int, string>
     */
    private static function milestonePage(
        string $repository,
        array $target,
        array $milestones,
        array $domains,
        array $items,
        array $totals,
    ): array {
        $slug = (string) ($target['milestone'] ?? '');
        $domainPath = (string) ($target['domain_path'] ?? '');
        $milestone = $milestones[0] ?? null;
        $level = self::levelOf($target);

        $lines = [];
        $lines = array_merge($lines, self::breadcrumbs(
            $repository,
            self::milestoneChain($domainPath, $slug),
        ));

        $lines[] = '<header class="section-head">';
        $lines[] = '<h2 class="section-title">'
            . self::escape($milestone === null ? $slug : self::milestoneTitle($milestone)) . '</h2>';
        if ($milestone !== null) {
            $displayName = (string) ($milestone['display_name'] ?? $slug);
            if ($displayName !== '' && $displayName !== self::milestoneTitle($milestone)) {
                $lines[] = '<span class="chapter-name">' . self::escape($displayName) . '</span>';
            }
        }
        $lines[] = '<span class="chapter-slug">' . self::escape($slug) . '</span>';
        $lines[] = '</header>';

        $lines = array_merge($lines, self::overviewSection($items, $totals, $level));
        if ($level->showsLists()) {
            $lines = array_merge($lines, self::ticketChapters($repository, $items));
        } elseif ($level->showsRates()) {
            // The story strip without the ticket rows.
            $lines[] = '<p class="story-text">' . self::escape(self::storyOf($items, $totals)) . '</p>';
        }
        $lines = array_merge($lines, self::noteSection($milestone));

        return $lines;
    }

    /**
     * The progress note (所感) of a milestone, when the model allows it.
     *
     * The note is carried by the projection only at `full_open` and only for an authenticated
     * viewer, so the renderer shows it when the projection carries it and shows nothing else
     * when it does not.
     *
     * @param array<string, mixed>|null $milestone The milestone of the projection.
     *
     * @return array<int, string>
     */
    private static function noteSection(?array $milestone): array
    {
        if ($milestone === null) {
            return [];
        }
        $note = $milestone['note'] ?? null;
        if (!is_string($note) || $note === '') {
            return [];
        }
        $lines = [];
        $lines[] = '<section class="note" data-note="milestone">';
        $lines[] = '<h2 class="section-heading">所感</h2>';
        $lines[] = '<p class="note-text">' . self::escape($note) . '</p>';
        $lines[] = '</section>';
        return $lines;
    }

    /**
     * The ticket chapters of a milestone: the four groups of the statuses.
     *
     * @param string $repository The name of the repository.
     * @param array<int, array<string, mixed>> $items The items of the projection.
     *
     * @return array<int, string>
     */
    private static function ticketChapters(string $repository, array $items): array
    {
        if ($items === []) {
            $lines = [];
            $lines[] = '<section class="chapters">';
            $lines[] = '<p class="story-text">このマイルストーンにはまだチケットがありません。</p>';
            $lines[] = '</section>';
            return $lines;
        }

        $grouped = self::groupByGroup($items);

        $lines = [];
        $lines[] = '<section class="chapters">';
        $lines[] = '<h2 class="section-heading">チケット</h2>';
        foreach (self::GROUPS as $group) {
            $key = $group['group'];
            $rows = $grouped[$key] ?? [];
            if ($rows === []) {
                continue;
            }
            $lines[] = '<div class="group" data-group="' . self::escape($key) . '">';
            $lines[] = '<h3 class="group-heading">' . self::escape($group['heading'])
                . ' <span class="group-count">' . count($rows) . '</span></h3>';
            $lines[] = '<ul class="tickets">';
            foreach ($rows as $ticket) {
                $lines = array_merge($lines, self::ticketRow($repository, $ticket));
            }
            $lines[] = '</ul>';
            $lines[] = '</div>';
        }
        $lines[] = '</section>';
        return $lines;
    }

    /**
     * The page of a ticket.
     *
     * @param string $repository The name of the repository.
     * @param array<string, mixed> $target The target of the projection.
     * @param array<int, array<string, mixed>> $milestones The milestones of the projection.
     * @param array<int, array<string, mixed>> $domains The domains of the projection.
     * @param array<int, array<string, mixed>> $items The items of the projection.
     * @param array<int, array<string, mixed>> $history The history of the ticket.
     * @param array<string, mixed> $totals The aggregates of the subtree of the target.
     *
     * @return array<int, string>
     */
    private static function ticketPage(
        string $repository,
        array $target,
        array $milestones,
        array $domains,
        array $items,
        array $history,
        array $totals,
    ): array {
        $ticketId = (string) ($target['ticket_id'] ?? '');
        $ticket = $items[0] ?? null;
        $state = $ticket === null ? '' : (string) ($ticket['state'] ?? '');
        $title = $ticket === null ? $ticketId : (string) ($ticket['title'] ?? '');
        if ($title === '') {
            $title = $ticketId;
        }
        $kind = $ticket === null ? '' : (string) ($ticket['kind'] ?? '');
        $labels = $ticket === null || !is_array($ticket['labels'] ?? null) ? [] : $ticket['labels'];
        $domainPath = $ticket === null ? (string) ($target['domain_path'] ?? '') : (string) ($ticket['domain_path'] ?? '');
        $milestoneSlug = $ticket === null ? (string) ($target['milestone'] ?? '') : (string) ($ticket['milestone'] ?? '');

        $lines = [];
        $chain = self::domainChain($domainPath);
        if ($milestoneSlug !== '') {
            $chain[] = ['kind' => 'milestone', 'slug' => $milestoneSlug, 'path' => $domainPath];
        }
        $chain[] = ['kind' => 'ticket', 'slug' => $ticketId, 'path' => $domainPath];
        $lines = array_merge($lines, self::breadcrumbs($repository, $chain));

        $lines[] = '<header class="section-head">';
        $lines[] = '<h2 class="section-title">' . self::escape($title) . '</h2>';
        $lines[] = '<span class="ticket-id">' . self::escape($ticketId) . '</span>';
        if ($state !== '') {
            $lines[] = '<span class="chip chip-' . self::escape(self::chipClass($state)) . '">'
                . self::escape(self::statusLabel($state)) . '</span>';
        }
        $lines[] = '</header>';

        // The badges of the ticket (TOWER-M2 design 6.4). The row of the badges sits right under
        // the head of the section: the title, the identity of the ticket and the state chip are
        // above it. The row is drawn only when the projection carries the badges, and the
        // projection carries them only for an authenticated viewer (design 6.3).
        $lines = array_merge($lines, self::badgeRow($repository, self::badgesOf($ticket)));

        $lines[] = '<section class="meta" data-meta="ticket">';
        $lines[] = '<ul class="meta-list">';
        if ($kind !== '') {
            $lines[] = '<li class="meta-item" data-meta="kind">'
                . '<span class="meta-label">種別</span>'
                . '<span class="meta-value">' . self::escape($kind) . '</span></li>';
        }
        if ($milestoneSlug !== '') {
            $lines[] = '<li class="meta-item" data-meta="milestone">'
                . '<span class="meta-label">マイルストーン</span>'
                . '<span class="meta-value"><a class="meta-link" href="'
                . self::escape(self::milestoneUrl($repository, $domainPath, $milestoneSlug)) . '">'
                . self::escape($milestoneSlug) . '</a></span></li>';
        }
        if ($domainPath !== '') {
            $lines[] = '<li class="meta-item" data-meta="domain">'
                . '<span class="meta-label">ドメイン</span>'
                . '<span class="meta-value"><a class="meta-link" href="'
                . self::escape(self::domainUrl($repository, $domainPath)) . '">'
                . self::escape($domainPath) . '</a></span></li>';
        }
        if ($labels !== []) {
            $lines[] = '<li class="meta-item" data-meta="labels">'
                . '<span class="meta-label">ラベル</span>'
                . '<span class="meta-value"><span class="tags">';
            foreach ($labels as $label) {
                if (!is_string($label) || $label === '') {
                    continue;
                }
                $lines[] = '<span class="tag">' . self::escape($label) . '</span>';
            }
            $lines[] = '</span></span></li>';
        }
        $lines[] = '</ul>';
        $lines[] = '</section>';

        $lines = array_merge($lines, self::instructionSection($ticket));
        $lines = array_merge($lines, self::historySection($history));

        return $lines;
    }

    /**
     * The instruction of a ticket, when the model allows it.
     *
     * The instruction is carried by the projection only at `full_open` and only for an
     * authenticated viewer, so the renderer shows it in a clearly marked section when the
     * projection carries it, and shows nothing at all when it does not.
     *
     * @param array<string, mixed>|null $ticket The ticket of the projection.
     *
     * @return array<int, string>
     */
    private static function instructionSection(?array $ticket): array
    {
        if ($ticket === null) {
            return [];
        }
        $instruction = $ticket['instruction'] ?? null;
        if (!is_string($instruction) || $instruction === '') {
            return [];
        }
        $lines = [];
        $lines[] = '<section class="instruction" data-instruction="ticket">';
        $lines[] = '<h2 class="section-heading">指示</h2>';
        $lines[] = '<div class="instruction-text">' . self::escape($instruction) . '</div>';
        $lines[] = '</section>';
        return $lines;
    }

    /**
     * The HISTORY of a ticket: every ticket entry of the ledger, newest first.
     *
     * @param array<int, array<string, mixed>> $history The history of the ticket.
     *
     * @return array<int, string>
     */
    private static function historySection(array $history): array
    {
        $lines = [];
        $lines[] = '<section class="history" data-history="ticket">';
        $lines[] = '<h2 class="section-heading">履歴</h2>';
        if ($history === []) {
            $lines[] = '<p class="story-text">履歴はまだありません。</p>';
            $lines[] = '</section>';
            return $lines;
        }
        $lines[] = '<ul class="history-list">';
        foreach ($history as $entry) {
            $status = (string) ($entry['status'] ?? '');
            $actor = (string) ($entry['actor_id'] ?? '');
            $createdAt = (string) ($entry['created_at'] ?? '');
            $lines[] = '<li class="history-entry">';
            if ($status !== '') {
                $lines[] = '<span class="chip chip-' . self::escape(self::chipClass($status)) . '">'
                    . self::escape(self::statusLabel($status)) . '</span>';
            }
            $lines[] = '<span class="history-actor">' . self::escape($actor) . '</span>';
            $lines[] = '<span class="history-time">' . self::escape($createdAt) . '</span>';
            $lines[] = '</li>';
        }
        $lines[] = '</ul>';
        $lines[] = '</section>';
        return $lines;
    }

    /**
     * The breadcrumb of a page: the repository, the chain of the domains and the node itself.
     *
     * The chain is a list of parts, and every part knows whether it is a domain or a milestone.
     * The domains are addressed by their bare path, and the milestones by their sigil, so that
     * every link of the breadcrumb is an address the front answers.
     *
     * @param string $repository The name of the repository.
     * @param array<int, array{kind: string, slug: string, path: string}> $chain The chain of the
     *                                                                        parts, from the root
     *                                                                        down.
     *
     * @return array<int, string>
     */
    private static function breadcrumbs(string $repository, array $chain): array
    {
        $lines = [];
        $lines[] = '<nav class="breadcrumbs" aria-label="パンくず">';
        $lines[] = '<a class="breadcrumb" href="/' . self::escape($repository) . '.mewmew">'
            . self::escape($repository) . '.mewmew</a>';
        $last = count($chain) - 1;
        foreach ($chain as $index => $part) {
            $lines[] = '<span class="breadcrumb-separator">/</span>';
            if ($index === $last) {
                $lines[] = '<span class="breadcrumb-current">' . self::escape($part['slug']) . '</span>';
                continue;
            }
            $href = $part['kind'] === 'milestone'
                ? self::milestoneUrl($repository, $part['path'], $part['slug'])
                : self::domainUrl($repository, $part['path']);
            $lines[] = '<a class="breadcrumb" href="' . self::escape($href) . '">'
                . self::escape($part['slug']) . '</a>';
        }
        $lines[] = '</nav>';
        return $lines;
    }

    /**
     * The chain of the parts of a domain path, from the root down.
     *
     * @return array<int, array{kind: string, slug: string, path: string}>
     */
    private static function domainChain(string $domainPath): array
    {
        if ($domainPath === '') {
            return [];
        }
        $chain = [];
        $parts = explode('/', $domainPath);
        $path = '';
        foreach ($parts as $part) {
            $path = $path === '' ? $part : $path . '/' . $part;
            $chain[] = ['kind' => 'domain', 'slug' => $part, 'path' => $path];
        }
        return $chain;
    }

    /**
     * The chain of the parts of a milestone: the domains above it and the milestone itself.
     *
     * @return array<int, array{kind: string, slug: string, path: string}>
     */
    private static function milestoneChain(string $domainPath, string $slug): array
    {
        $chain = self::domainChain($domainPath);
        $chain[] = ['kind' => 'milestone', 'slug' => $slug, 'path' => $domainPath];
        return $chain;
    }

    /**
     * The name the front shows for a domain.
     *
     * @param array<int, array<string, mixed>> $domains The domains of the projection.
     * @param string $domainPath The slug path of the domain.
     */
    private static function domainName(array $domains, string $domainPath): string
    {
        foreach ($domains as $domain) {
            if ((string) ($domain['path'] ?? '') === $domainPath) {
                $name = (string) ($domain['display_name'] ?? $domain['slug'] ?? '');
                return $name === '' ? $domainPath : $name;
            }
        }
        return $domainPath;
    }

    /**
     * The title the front shows for a milestone.
     *
     * @param array<string, mixed> $milestone The milestone.
     */
    private static function milestoneTitle(array $milestone): string
    {
        $title = (string) ($milestone['title'] ?? '');
        if ($title !== '') {
            return $title;
        }
        $displayName = (string) ($milestone['display_name'] ?? '');
        return $displayName === '' ? (string) ($milestone['slug'] ?? '') : $displayName;
    }

    /**
     * The slug path of the domain a milestone belongs to.
     *
     * The milestone of the projection carries the identity of its domain, and the path of the
     * milestone itself is the path of the domain and the slug after it. The path of the domain is
     * therefore the path of the milestone without its last part.
     *
     * @param array<string, mixed> $milestone The milestone.
     */
    private static function domainPathOfMilestone(array $milestone): string
    {
        $path = (string) ($milestone['path'] ?? '');
        $position = strrpos($path, '/');
        if ($position === false) {
            return '';
        }
        return substr($path, 0, $position);
    }

    /**
     * The address of a milestone.
     *
     * The milestone is addressed by its sigil. The last segment of the path carries the suffix,
     * so the domain of the milestone and the sigil share one segment.
     *
     * @param string $repository The name of the repository.
     * @param string $domainPath The slug path of the domain of the milestone.
     * @param string $slug The slug of the milestone.
     */
    private static function milestoneUrl(string $repository, string $domainPath, string $slug): string
    {
        if ($domainPath === '') {
            return '/' . $repository . '.mewmew/@' . $slug;
        }
        $position = (int) strrpos($domainPath, '/');
        $prefix = substr($domainPath, 0, $position + 1);
        $last = substr($domainPath, $position + 1);
        return '/' . $repository . '.mewmew/' . $prefix . $last . '@' . $slug;
    }
    /**
     * The address of a domain.
     *
     * @param string $repository The name of the repository.
     * @param string $domainPath The slug path of the domain.
     */
    private static function domainUrl(string $repository, string $domainPath): string
    {
        return '/' . $repository . '.mewmew' . ($domainPath === '' ? '' : '/' . $domainPath);
    }

    /**
     * The address of a ticket: the canonical form of it.
     *
     * The form is one segment: the chain of the domain, the milestone behind its sigil and the
     * number of the ticket behind its own sigil. The parts that are absent are left out, and the
     * domain chain is written with a slash between its parts.
     *
     * A ticket whose current milestone binding is null carries no milestone, so its canonical
     * address is the ROOT one: `/{repository}.mewmew/!{number}`. The domain chain is left out,
     * because the root address names the ticket by its number alone, and the domain chain of the
     * ticket would name an address that the root address form does not use (TOWER-8-UNASSIGNED).
     *
     * @param string $repository The name of the repository.
     * @param array<string, mixed> $ticket The ticket.
     */
    private static function ticketUrl(string $repository, array $ticket): string
    {
        $domainPath = (string) ($ticket['domain_path'] ?? '');
        $milestone = (string) ($ticket['milestone'] ?? '');
        $number = self::numberOfTicket((string) ($ticket['ticket_id'] ?? ''));

        if ($milestone === '') {
            // The ticket carries no milestone: its canonical address is the root one.
            if ($number === null) {
                return '/' . $repository . '.mewmew';
            }
            return '/' . $repository . '.mewmew/!' . $number;
        }

        // The last segment of the path carries the suffixes. The domain of the ticket is the
        // segment itself, when there is one.
        $position = $domainPath === '' ? -1 : (int) strrpos($domainPath, '/');
        $segment = $position < 0 ? '' : substr($domainPath, $position + 1);
        $prefix = $position < 0 ? '' : substr($domainPath, 0, $position + 1);

        $segment .= '@' . $milestone;
        if ($number !== null) {
            $segment .= '!' . $number;
        }

        if ($segment === '') {
            return '/' . $repository . '.mewmew';
        }

        return '/' . $repository . '.mewmew/' . $prefix . $segment;
    }

    /**
     * The number the trailing digits of the identity of a ticket name, or null when it names none.
     */
    private static function numberOfTicket(string $identity): ?int
    {
        if (preg_match('/([0-9]+)$/', $identity, $matches) !== 1) {
            return null;
        }
        $digits = ltrim($matches[1], '0');
        return $digits === '' ? 0 : (int) $digits;
    }

    /**
     * The items of the projection, grouped by the milestone they belong to.
     *
     * @param array<int, array<string, mixed>> $items The items of the projection.
     *
     * @return array<string, array<int, array<string, mixed>>>
     */
    private static function groupByMilestone(array $items): array
    {
        $grouped = [];
        foreach ($items as $item) {
            $milestone = (string) ($item['milestone'] ?? '');
            if ($milestone === '') {
                continue;
            }
            $grouped[$milestone][] = $item;
        }
        return $grouped;
    }

    /**
     * The items of the projection, grouped by the status group they belong to.
     *
     * @param array<int, array<string, mixed>> $items The items of the projection.
     *
     * @return array<string, array<int, array<string, mixed>>>
     */
    private static function groupByGroup(array $items): array
    {
        $grouped = [];
        foreach ($items as $item) {
            $grouped[self::groupOf((string) ($item['state'] ?? ''))][] = $item;
        }
        return $grouped;
    }

    /**
     * The status group a status belongs to.
     */
    private static function groupOf(string $state): string
    {
        if ($state === 'accepted') {
            return 'done';
        }
        if (in_array($state, self::IN_PROGRESS_STATES, true)) {
            return 'moving';
        }
        if (in_array($state, self::UPCOMING_STATES, true)) {
            return 'ahead';
        }
        return 'ended';
    }

    /**
     * The counts of the items per group.
     *
     * @param array<int, array<string, mixed>> $items The items of the projection.
     *
     * @return array<string, int>
     */
    private static function countsByGroup(array $items): array
    {
        $counts = [];
        foreach ($items as $item) {
            $group = self::groupOf((string) ($item['state'] ?? ''));
            $counts[$group] = ($counts[$group] ?? 0) + 1;
        }
        return $counts;
    }

    /**
     * The number of the items that belong to a domain or to its subtree.
     *
     * @param array<int, array<string, mixed>> $items The items of the projection.
     * @param string $domainPath The slug path of the domain.
     */
    private static function ticketsOfDomain(array $items, string $domainPath): int
    {
        $total = 0;
        foreach ($items as $item) {
            $path = (string) ($item['domain_path'] ?? '');
            if ($path === $domainPath || str_starts_with($path, $domainPath . '/')) {
                $total++;
            }
        }
        return $total;
    }

    /**
     * The story of a set of items: the sentence that tells where the work stands.
     *
     * The vitals of the sentence (the total, the completed count and the cancelled count) come
     * from the aggregates of the subtree, so that the sentence counts the tickets the viewer may
     * not read. The rest of the sentence is made of the items the projection lists.
     *
     * @param array<int, array<string, mixed>> $items The items of the projection.
     * @param array<string, mixed> $totals The aggregates of the subtree of the target.
     */
    private static function storyOf(array $items, array $totals = []): string
    {
        $counts = self::countsByStatus($items);
        $total = self::totalOf($totals, $items);
        if ($total === 0) {
            return 'まだ何もありません。最初のチケットが登録されると、この場所で進捗が語られます。';
        }

        $cancelled = self::cancelledOf($totals, $items);
        $living = $total - $cancelled;
        $accepted = self::completedOf($totals, $items);

        $parts = [];
        foreach (self::STATUS_LABELS as $status => $label) {
            if (!isset($counts[$status])) {
                continue;
            }
            $parts[] = $label . ' ' . $counts[$status] . ' 件';
        }

        $sentence = '全 ' . $total . ' 件のうち ' . $accepted . ' 件が完了し、'
            . implode('、', $parts) . '（完了 ' . $accepted . ' / ' . $living . '）';

        $moving = self::groupByGroup($items)['moving'] ?? [];
        if ($moving !== []) {
            $first = $moving[0];
            $name = (string) ($first['title'] ?? '');
            if ($name === '') {
                $name = (string) ($first['ticket_id'] ?? '');
            }
            $sentence .= '。いまは『' . $name . '』が進行中です。';
        }

        return $sentence . '。';
    }

    /**
     * The disclosure level of a member of the projection.
     *
     * A member that carries no level is at the summary level: the projection of a tower that
     * knows no levels yet behaves as it always did.
     *
     * @param array<string, mixed> $member The member of the projection.
     */
    private static function levelOf(array $member): DisclosureLevel
    {
        $name = $member['level'] ?? null;
        if (!is_string($name) || $name === '') {
            return DisclosureLevel::of(DisclosureLevel::SUMMARY_OPEN);
        }
        return DisclosureLevel::of($name);
    }

    /**
     * The total of the tickets of a subtree.
     *
     * The aggregate of the projection counts the whole subtree, whatever the levels below it are.
     * When the projection carries no aggregate, the number of the listed items is used.
     *
     * @param array<string, mixed> $totals The aggregate of the subtree.
     * @param array<int, array<string, mixed>>|int $items The listed items, or their number.
     */
    private static function totalOf(array $totals, array|int $items): int
    {
        if (isset($totals['total']) && is_int($totals['total'])) {
            return $totals['total'];
        }
        return is_int($items) ? $items : count($items);
    }

    /**
     * The completed count of the tickets of a subtree.
     *
     * @param array<string, mixed> $totals The aggregate of the subtree.
     * @param array<int, array<string, mixed>> $items The listed items.
     */
    private static function completedOf(array $totals, array $items): int
    {
        if (isset($totals['completed']) && is_int($totals['completed'])) {
            return $totals['completed'];
        }
        return self::countsByStatus($items)['accepted'] ?? 0;
    }

    /**
     * The cancelled count of the tickets of a subtree.
     *
     * @param array<string, mixed> $totals The aggregate of the subtree.
     * @param array<int, array<string, mixed>> $items The listed items.
     */
    private static function cancelledOf(array $totals, array $items): int
    {
        if (isset($totals['cancelled']) && is_int($totals['cancelled'])) {
            return $totals['cancelled'];
        }
        return self::countsByStatus($items)['cancelled'] ?? 0;
    }

    /**
     * A group of the aggregates of the projection.
     *
     * @param array<string, mixed> $totals The aggregates of the subtree of the target.
     * @param string $name The name of the group.
     *
     * @return array<string, mixed>
     */
    private static function groupOfTotals(array $totals, string $name): array
    {
        $group = $totals[$name] ?? null;
        return is_array($group) ? $group : [];
    }

    /**
     * The counts of the items per status.
     *
     * @param array<int, array<string, mixed>> $items The items of the projection.
     *
     * @return array<string, int>
     */
    private static function countsByStatus(array $items): array
    {
        $counts = [];
        foreach ($items as $item) {
            $state = (string) ($item['state'] ?? '');
            if ($state === '') {
                continue;
            }
            $counts[$state] = ($counts[$state] ?? 0) + 1;
        }
        return $counts;
    }

    /**
     * The Japanese label of a status.
     */
    private static function statusLabel(string $state): string
    {
        return self::STATUS_LABELS[$state] ?? $state;
    }

    /**
     * The class of the chip of a status.
     */
    private static function chipClass(string $state): string
    {
        if ($state === 'accepted') {
            return 'done';
        }
        if (in_array($state, self::IN_PROGRESS_STATES, true)) {
            return 'moving';
        }
        if (in_array($state, self::UPCOMING_STATES, true)) {
            return 'ahead';
        }
        if ($state === 'cancelled') {
            return 'cancelled';
        }
        if ($state === 'failed' || $state === 'rejected') {
            return 'failed';
        }
        return 'other';
    }

    /**
     * The Japanese label of the state of a domain.
     */
    private static function domainStateLabel(string $state): string
    {
        return match ($state) {
            'active' => '稼働中',
            'frozen' => '凍結',
            'mounted' => '委譲済み',
            default => $state,
        };
    }

    /**
     * One ticket row: the identity, the title, the status chip and the labels.
     *
     * @param string $repository The name of the repository.
     * @param array<string, mixed> $ticket The ticket.
     *
     * @return array<int, string>
     */
    private static function ticketRow(string $repository, array $ticket): array
    {
        $id = (string) ($ticket['ticket_id'] ?? '');
        $title = (string) ($ticket['title'] ?? '');
        if ($title === '') {
            $title = $id;
        }
        $state = (string) ($ticket['state'] ?? '');
        $labels = is_array($ticket['labels'] ?? null) ? $ticket['labels'] : [];

        $lines = [];
        $lines[] = '<li class="ticket" data-ticket="' . self::escape($id) . '">';
        $lines[] = '<span class="ticket-id">' . self::escape($id) . '</span>';
        $lines[] = '<span class="ticket-title"><a class="ticket-link" href="'
            . self::escape(self::ticketUrl($repository, $ticket)) . '">' . self::escape($title) . '</a></span>';
        if ($state !== '') {
            $lines[] = '<span class="chip chip-' . self::escape(self::chipClass($state)) . '">'
                . self::escape(self::statusLabel($state)) . '</span>';
        }
        // The badges of the ticket, in the reduced form of the design 6.4: the row of the badges
        // sits at the right end of the row, beside the state chip. The rules of the badges are the
        // rules of the page: one badge per role, the same actor in two roles has two badges, and
        // a role nobody holds is the empty badge.
        $lines = array_merge($lines, self::badgeRow($repository, self::badgesOf($ticket), true));
        if ($labels !== []) {
            $lines[] = '<span class="tags">';
            foreach ($labels as $label) {
                if (!is_string($label) || $label === '') {
                    continue;
                }
                $lines[] = '<span class="tag">' . self::escape($label) . '</span>';
            }
            $lines[] = '</span>';
        }
        $lines[] = '</li>';
        return $lines;
    }

    /**
     * The badges of one item of the projection.
     *
     * The badges are carried only for an authenticated viewer (TOWER-M2 design 6.3), so an item
     * that carries no badges holds no badge at all: the renderer draws no row of badges for it.
     *
     * @param array<string, mixed>|null $item The item of the projection.
     *
     * @return array<int, array<string, mixed>>
     */
    private static function badgesOf(?array $item): array
    {
        if ($item === null) {
            return [];
        }
        return self::listOf($item['badges'] ?? null);
    }

    /**
     * The row of the badges of a ticket (TOWER-M2 design 6.4).
     *
     * The order of the row is the order of the design 6.4: the creator, the operator, the worker,
     * the auditor and the top auditor. The row is not thinned: a role nobody holds stays in the
     * row as the empty badge, the grey circle of the design 6.4.
     *
     * @param string $repository The name of the repository.
     * @param array<int, array<string, mixed>> $badges The badges of the ticket.
     * @param bool $small Whether the reduced form of the row is wanted. The reduced form is the
     *                    one of the rows of the lists of the tickets (design 6.4).
     *
     * @return array<int, string>
     */
    private static function badgeRow(string $repository, array $badges, bool $small = false): array
    {
        if ($badges === []) {
            return [];
        }

        $lines = [];
        $lines[] = '<div class="actor-badges' . ($small ? ' actor-badges-small' : '') . '"'
            . ' data-badges="ticket" role="list">';
        foreach ($badges as $badge) {
            $lines = array_merge($lines, self::badge($repository, $badge, $small));
        }
        $lines[] = '</div>';
        return $lines;
    }

    /**
     * One badge of a ticket (TOWER-M2 design 6.4).
     *
     * The badge is tied to the title of the target: the `title` attribute carries the name of the
     * role and the name of the actor, and the badge has a reading role of its own.
     *
     * An actor that has an icon is drawn with the image of it, and an actor that has none is drawn
     * with the initial of its name in the circle (the design 5.6 and the design 6.4). The two are
     * never drawn at the same time.
     *
     * @param string $repository The name of the repository.
     * @param array<string, mixed> $badge The badge of the projection.
     * @param bool $small Whether the reduced form of the badge is wanted.
     *
     * @return array<int, string>
     */
    private static function badge(string $repository, array $badge, bool $small): array
    {
        $role = (string) ($badge['role'] ?? '');
        $label = (string) ($badge['label'] ?? '');
        $actorId = (string) ($badge['actor_id'] ?? '');
        $displayName = (string) ($badge['display_name'] ?? '');
        $iconUrl = (string) ($badge['icon_url'] ?? '');

        if ($actorId === '') {
            // The role is unset: the badge is the empty one, the grey circle with no icon. Its
            // label is the name of the role alone (design 6.4).
            $title = $label;
            $lines = [];
            $lines[] = '<span class="actor-badge actor-badge-empty" data-badge="'
                . self::escape($role) . '" role="listitem" title="' . self::escape($title) . '">';
            $lines[] = '<span class="actor-badge-letter"></span>';
            $lines[] = '</span>';
            return $lines;
        }

        $title = $label . '：' . ($displayName === '' ? $actorId : $displayName);
        $lines = [];
        $lines[] = '<span class="actor-badge" data-badge="' . self::escape($role) . '"'
            . ' role="listitem" title="' . self::escape($title) . '">';
        if ($iconUrl !== '') {
            $lines[] = '<img class="actor-badge-image" src="' . self::escape($iconUrl)
                . '" alt="" width="24" height="24" loading="lazy" decoding="async">';
        } else {
            $lines[] = '<span class="actor-badge-letter">'
                . self::escape(self::initialOf($displayName, $actorId)) . '</span>';
        }
        $lines[] = '</span>';
        return $lines;
    }

    /**
     * The initial of an actor, for the circle of the badge (TOWER-M2 design 6.4).
     *
     * The initial is the first character of the name of the actor, and the first character of the
     * identity of the actor when the name is empty. The identity of an actor has the form
     * `actor:{namespace}:{actor_id}`, and the initial of the alias form `actor:boss` is the first
     * character of the name behind the separator.
     *
     * @param string $displayName The name of the actor.
     * @param string $actorId The complete identity of the actor.
     */
    private static function initialOf(string $displayName, string $actorId): string
    {
        $source = $displayName !== '' ? $displayName : self::nameBehindIdentity($actorId);
        if ($source === '') {
            return '';
        }
        $character = mb_substr($source, 0, 1, 'UTF-8');
        return $character === false ? '' : $character;
    }

    /**
     * The name of an actor behind the separators of its identity.
     *
     * The identity of an actor is `actor:{namespace}:{actor_id}`, and the identity of the boss is
     * the alias form `actor:boss`. The initial of the alias is the first character of the name
     * behind the separator (design 6.4).
     *
     * @param string $actorId The complete identity of the actor.
     */
    private static function nameBehindIdentity(string $actorId): string
    {
        $parts = explode(':', $actorId);
        $last = end($parts);
        return $last === false ? '' : $last;
    }

    /**
     * The list of the items of an array shaped member of the projection.
     *
     * @return array<int, array<string, mixed>>
     */
    private static function listOf(mixed $value): array
    {
        if (!is_array($value)) {
            return [];
        }
        $list = [];
        foreach ($value as $entry) {
            if (is_array($entry)) {
                $list[] = $entry;
            }
        }
        return $list;
    }

    /**
     * Escapes a text for the HTML document.
     */
    private static function escape(string $text): string
    {
        return htmlspecialchars($text, ENT_QUOTES | ENT_SUBSTITUTE, 'UTF-8');
    }
}
