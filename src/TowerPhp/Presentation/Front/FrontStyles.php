<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

/**
 * The style sheet of the front of the tower.
 *
 * The front has two documents: the view of a repository, a domain or a milestone, and the page
 * of the sign in. Both are drawn in the same language, so the rules of the design live here, once,
 * and both documents carry them inline.
 *
 * The style sheet carries no external resource at all: no web font, no image and no script. The
 * page is a document that works without a network.
 */
final class FrontStyles
{
    /**
     * The style sheet of the front.
     */
    public static function sheet(): string
    {
        return <<<'CSS'
:root {
  --paper: #faf7f2;
  --ink: #23202b;
  --ink-soft: #5d5866;
  --accent: #b7791f;
  --line: #e7e0d2;
  --card: #fffdf9;
  --chip-done: #2f9e44;
  --chip-moving: #e8590c;
  --chip-ahead: #748ffc;
  --chip-failed: #e03131;
  --chip-cancelled: #868e96;
  --shadow: 0 1px 2px rgba(35, 32, 43, .05), 0 8px 24px rgba(35, 32, 43, .06);
}
@media (prefers-color-scheme: dark) {
  :root {
    --paper: #17181c;
    --ink: #e8e6e1;
    --ink-soft: #a7a29a;
    --accent: #d9a441;
    --line: #33363d;
    --card: #1f2126;
    --shadow: 0 1px 2px rgba(0, 0, 0, .4), 0 8px 24px rgba(0, 0, 0, .35);
  }
}
* { box-sizing: border-box; }
html { -webkit-text-size-adjust: 100%; }
body {
  margin: 0;
  background: var(--paper);
  color: var(--ink);
  font-family: -apple-system, BlinkMacSystemFont, "Hiragino Sans", "Yu Gothic UI", "Noto Sans JP", "Segoe UI", sans-serif;
  font-size: 16px;
  line-height: 1.7;
}
.page { max-width: 880px; margin: 0 auto; padding: 40px 24px 64px; }
.page-narrow { max-width: 480px; }
.header { margin-bottom: 28px; }
.header-main { display: flex; align-items: baseline; flex-wrap: wrap; gap: 12px; }
.header-title {
  font-family: "Hiragino Mincho ProN", "Yu Mincho", serif;
  font-size: 30px;
  font-weight: 700;
  letter-spacing: .01em;
  margin: 0;
}
.header-subtitle { margin: 6px 0 0; color: var(--ink-soft); font-size: 14px; }
.header-rule { height: 2px; margin-top: 20px; background: var(--accent); border-radius: 2px; }
.badge {
  display: inline-block;
  padding: 2px 10px;
  border-radius: 999px;
  font-size: 12px;
  letter-spacing: .04em;
  border: 1px solid var(--line);
  color: var(--ink-soft);
  background: var(--card);
}
.badge-full { border-color: var(--accent); color: var(--accent); }
.story { margin-bottom: 32px; }
.story-text {
  margin: 0;
  font-family: "Hiragino Mincho ProN", "Yu Mincho", serif;
  font-size: 19px;
  line-height: 1.9;
}
.story-detail { color: var(--ink-soft); font-size: 16px; }
.story-progress { color: var(--ink-soft); font-size: 16px; }
.section-heading {
  font-family: "Hiragino Mincho ProN", "Yu Mincho", serif;
  font-size: 20px;
  margin: 0 0 14px;
  padding-bottom: 6px;
  border-bottom: 1px solid var(--line);
}
.domain-grid { list-style: none; margin: 0 0 32px; padding: 0; display: grid; gap: 12px; grid-template-columns: repeat(auto-fill, minmax(220px, 1fr)); }
.domain-card {
  background: var(--card);
  border: 1px solid var(--line);
  border-radius: 12px;
  box-shadow: var(--shadow);
  padding: 14px 16px;
}
.domain-name { margin: 0; font-weight: 600; }
.domain-path { margin: 2px 0 0; color: var(--ink-soft); font-size: 13px; }
.domain-state { margin: 6px 0 0; font-size: 12px; color: var(--accent); }
.domain-mount { margin: 4px 0 0; font-size: 12px; color: var(--ink-soft); }
.chapters { display: block; }
.chapter {
  background: var(--card);
  border: 1px solid var(--line);
  border-radius: 12px;
  box-shadow: var(--shadow);
  padding: 20px 22px;
  margin-bottom: 18px;
}
.chapter-head { display: flex; align-items: baseline; flex-wrap: wrap; gap: 10px; }
.chapter-title {
  font-family: "Hiragino Mincho ProN", "Yu Mincho", serif;
  font-size: 21px;
  margin: 0;
}
.chapter-slug { color: var(--ink-soft); font-size: 12px; letter-spacing: .05em; }
.chapter-name { color: var(--ink-soft); font-size: 14px; }
.chapter-progress { display: flex; align-items: center; gap: 12px; margin: 14px 0 10px; }
.bar { flex: 1; height: 8px; border-radius: 999px; background: var(--line); overflow: hidden; }
.bar-fill { height: 100%; background: var(--accent); border-radius: 999px; }
.bar-label { font-size: 13px; color: var(--ink-soft); min-width: 42px; text-align: right; }
.chapter-story {
  font-family: "Hiragino Mincho ProN", "Yu Mincho", serif;
  font-size: 17px;
  margin: 0 0 16px;
}
.group { margin-top: 16px; }
.group-heading {
  font-size: 13px;
  letter-spacing: .08em;
  color: var(--ink-soft);
  margin: 0 0 8px;
  font-weight: 600;
}
.group-count { color: var(--accent); }
.tickets { list-style: none; margin: 0; padding: 0; }
.ticket {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  gap: 8px;
  padding: 8px 0;
  border-top: 1px solid var(--line);
}
.ticket:first-child { border-top: none; }
.ticket-id { font-size: 12px; letter-spacing: .04em; color: var(--ink-soft); font-variant-numeric: tabular-nums; }
.ticket-title { flex: 1 1 260px; min-width: 0; }
.chip {
  display: inline-block;
  padding: 1px 9px;
  border-radius: 999px;
  font-size: 12px;
  color: #fff;
  white-space: nowrap;
}
.chip-done { background: var(--chip-done); }
.chip-moving { background: var(--chip-moving); }
.chip-ahead { background: var(--chip-ahead); }
.chip-failed { background: var(--chip-failed); }
.chip-cancelled { background: var(--chip-cancelled); }
.chip-other { background: var(--chip-cancelled); }
.tags { display: inline-flex; flex-wrap: wrap; gap: 6px; }
.tag {
  font-size: 12px;
  color: var(--ink-soft);
  border: 1px solid var(--line);
  border-radius: 6px;
  padding: 0 7px;
  background: var(--paper);
}
.footer { margin-top: 36px; padding-top: 14px; border-top: 1px solid var(--line); }
.footer-line {
  margin: 0;
  display: flex;
  justify-content: space-between;
  gap: 12px;
  color: var(--ink-soft);
  font-size: 13px;
}
.footer-brand { letter-spacing: .06em; }
.breadcrumbs {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  gap: 6px;
  margin-bottom: 18px;
  font-size: 13px;
  color: var(--ink-soft);
}
.breadcrumb { color: var(--ink-soft); text-decoration: none; }
.breadcrumb:hover { color: var(--accent); }
.breadcrumb-current { color: var(--ink); font-weight: 600; }
.breadcrumb-separator { color: var(--line); }
.section-head { display: flex; align-items: baseline; flex-wrap: wrap; gap: 10px; margin-bottom: 18px; }
.section-title {
  font-family: "Hiragino Mincho ProN", "Yu Mincho", serif;
  font-size: 24px;
  margin: 0;
}
.overview { margin-bottom: 32px; }
.overview-head { display: flex; align-items: center; flex-wrap: wrap; gap: 18px; margin-bottom: 14px; }
.overview-total { margin: 0; display: flex; align-items: baseline; gap: 6px; }
.overview-number {
  font-family: "Hiragino Mincho ProN", "Yu Mincho", serif;
  font-size: 34px;
  font-weight: 700;
  line-height: 1;
}
.overview-unit { color: var(--ink-soft); font-size: 13px; }
.group-counts { list-style: none; display: flex; flex-wrap: wrap; gap: 8px; margin: 0 0 12px; padding: 0; }
.group-count {
  display: inline-flex;
  align-items: baseline;
  gap: 6px;
  padding: 2px 10px;
  border: 1px solid var(--line);
  border-radius: 999px;
  background: var(--card);
  font-size: 12px;
}
.group-count-name { color: var(--ink-soft); }
.group-count-value { color: var(--accent); font-weight: 700; font-variant-numeric: tabular-nums; }
.status-counts { list-style: none; display: flex; flex-wrap: wrap; gap: 6px 14px; margin: 0 0 14px; padding: 0; font-size: 12px; }
.status-count { display: inline-flex; gap: 6px; }
.status-count-label { color: var(--ink-soft); }
.status-count-value { color: var(--ink); font-variant-numeric: tabular-nums; }
.index { margin-bottom: 32px; }
.index-grid { display: grid; gap: 14px; grid-template-columns: repeat(auto-fill, minmax(300px, 1fr)); }
.index-card {
  background: var(--card);
  border: 1px solid var(--line);
  border-radius: 12px;
  box-shadow: var(--shadow);
  padding: 18px 20px;
}
.index-card-head { display: flex; align-items: baseline; flex-wrap: wrap; gap: 10px; }
.index-card-title {
  font-family: "Hiragino Mincho ProN", "Yu Mincho", serif;
  font-size: 19px;
  margin: 0;
}
.index-card-link { color: inherit; text-decoration: none; }
.index-card-link:hover { color: var(--accent); }
.index-card-name { margin: 4px 0 0; color: var(--ink-soft); font-size: 13px; }
.index-card-link-line { margin: 12px 0 0; font-size: 13px; }
.index-card-more { color: var(--accent); text-decoration: none; }
.index-card-more:hover { text-decoration: underline; }
.domain-link { color: inherit; text-decoration: none; }
.domain-link:hover { color: var(--accent); }
.domain-total { margin: 6px 0 0; font-size: 12px; color: var(--ink-soft); }
.ticket-link { color: inherit; text-decoration: none; }
.ticket-link:hover { color: var(--accent); text-decoration: underline; }
.meta { margin-bottom: 28px; }
.meta-list { list-style: none; display: flex; flex-wrap: wrap; gap: 8px 24px; margin: 0; padding: 0; font-size: 13px; }
.meta-item { display: inline-flex; align-items: baseline; gap: 8px; }
.meta-label { color: var(--ink-soft); }
.meta-value { color: var(--ink); }
.meta-link { color: var(--accent); text-decoration: none; }
.meta-link:hover { text-decoration: underline; }
.history { margin-top: 8px; }
.history-list { list-style: none; margin: 0; padding: 0; }
.history-entry {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  gap: 10px;
  padding: 8px 0;
  border-top: 1px solid var(--line);
}
.history-entry:first-child { border-top: none; }
.history-actor { font-size: 13px; color: var(--ink); }
.history-time { font-size: 12px; color: var(--ink-soft); font-variant-numeric: tabular-nums; }
.form-card {
  background: var(--card);
  border: 1px solid var(--line);
  border-radius: 12px;
  box-shadow: var(--shadow);
  padding: 24px;
}
.form-error {
  margin: 0 0 16px;
  padding: 10px 12px;
  border-radius: 8px;
  border: 1px solid var(--chip-failed);
  color: var(--chip-failed);
  font-size: 14px;
}
.form-field { margin-bottom: 16px; }
.form-label { display: block; font-size: 13px; letter-spacing: .06em; color: var(--ink-soft); margin-bottom: 6px; }
.form-input {
  width: 100%;
  padding: 10px 12px;
  font-size: 16px;
  font-family: inherit;
  color: var(--ink);
  background: var(--paper);
  border: 1px solid var(--line);
  border-radius: 8px;
}
.form-input:focus { outline: 2px solid var(--accent); outline-offset: 1px; border-color: var(--accent); }
.form-submit {
  display: inline-block;
  padding: 10px 22px;
  font-size: 15px;
  font-family: inherit;
  color: #fff;
  background: var(--accent);
  border: 1px solid var(--accent);
  border-radius: 8px;
  cursor: pointer;
}
.form-note { margin: 16px 0 0; color: var(--ink-soft); font-size: 13px; }
.picker { list-style: none; margin: 0; padding: 0; }
.picker-item { margin-bottom: 10px; }
.picker-link {
  display: block;
  padding: 12px 16px;
  background: var(--card);
  border: 1px solid var(--line);
  border-radius: 12px;
  box-shadow: var(--shadow);
  color: var(--ink);
  text-decoration: none;
}
.picker-link:hover { border-color: var(--accent); }
@media (max-width: 640px) {
  .page { padding: 24px 16px 48px; }
  .header-title { font-size: 24px; }
  .story-text { font-size: 17px; }
  .chapter { padding: 16px 14px; }
  .domain-grid { grid-template-columns: 1fr; }
  .index-grid { grid-template-columns: 1fr; }
  .ticket-title { flex: 1 1 100%; }
  .form-card { padding: 18px 16px; }
  .section-title { font-size: 21px; }
  .overview-number { font-size: 28px; }
}
CSS;
    }
}
