using System.Net;
using System.Text;
using System.Text.Json;
using MeOwVERsE.Nyajesty.Board.Application;
using MeOwVERsE.Nyajesty.Board.Domain;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MeOwVERsE.Nyajesty.Board.Presentation;

public static partial class NyajestyWeb
{
    public static void MapNyajesty(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPanels();
        endpoints.MapGet("/api/board", (BoardReadModel board) => Results.Json(board.Snapshot));
        endpoints.MapGet("/", (HttpContext context, BoardReadModel board) =>
        {
            var query = context.Request.Query;
            var filter = new BoardFilter(query["status"], query["assignee"], query["kind"], query["keyword"]);
            var snapshot = board.Snapshot;
            var html = new StringBuilder("<h1>Nyajesty</h1><form method=get>");
            foreach (var field in new[] { "status", "assignee", "kind", "keyword" })
                html.Append($"<label>{field} <input name='{field}' value='{E(query[field])}'></label> ");
            html.Append("<button>絞り込み</button></form><main class=board>");
            foreach (var status in Statuses)
            {
                html.Append($"<section><h2>{status}</h2>");
                foreach (var card in snapshot.Cards.Where(c => c.Status == status && filter.Matches(c)))
                {
                    html.Append($"<article><a href='/tickets/{E(card.Id)}'>{E(card.Id)} {E(card.Title)}</a><p>担当: {E(card.Assignee)} / {E(card.Kind)} / 差し戻し: {card.RejectCount}</p>");
                    if (card.Stalled) html.Append("<strong>滞留警告</strong>");
                    if (card.WaitingFor.Length > 0) html.Append($"<strong>待ち: {E(string.Join(", ", card.WaitingFor))}</strong>");
                    html.Append("</article>");
                }
                html.Append("</section>");
            }
            html.Append("</main>");
            return Page(html.ToString(), snapshot, true);
        });
        endpoints.MapGet("/tickets/{id}", (string id, HttpContext context, IBoardApi api, BoardReadModel board) =>
        {
            try
            {
                var detail = api.Get(id);
                var token = context.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(context);
                var html = new StringBuilder($"<a href='/'>ボード</a><h1>{E(detail.Card.Id)} {E(detail.Card.Title)}</h1>");
                html.Append("<h2>boss 操作パネル</h2>");
                if (context.Request.Query["error"].Count > 0) html.Append($"<p role=alert>{E(context.Request.Query["error"])}</p>");
                string Form(string action) => $"<form method=post action='/tickets/{E(id)}/operations'><input type=hidden name='{E(token.FormFieldName)}' value='{E(token.RequestToken)}'><input type=hidden name=action value='{action}'><label>理由 <input name=reason required></label><label>セッション <input name=session></label>";
                html.Append(Form("transition"));
                foreach (var option in detail.Transitions)
                    html.Append($"<button name=target value='{E(option.Target)}' {(option.Enabled ? "" : "disabled")} title='{E(option.Reason)}'>{E(option.Target)}</button>");
                html.Append("</form>").Append(Form("force"));
                html.Append("<label>force の遷移先 <select name=target>");
                foreach (var status in Statuses.Where(s => s != detail.Card.Status)) html.Append($"<option>{status}</option>");
                html.Append("</select></label><label>承認文脈 <select name=authorization required>");
                foreach (var grant in detail.Authorizations)
                    html.Append($"<option value='{E(grant.Id)}'>{E(grant.Id)} / {E(grant.Actor)} / {E(grant.Reason)}</option>");
                html.Append($"</select></label><button {(detail.Authorizations.Length == 0 ? "disabled" : "")}>force 実行</button></form>");
                html.Append(Form("accept")).Append($"<button {(detail.CanAccept ? "" : "disabled")}>最終受理</button></form>");
                html.Append(Form("cancel")).Append($"<button {(detail.CanCancel ? "" : "disabled")}>取り消し</button></form>");
                foreach (var section in detail.Sections)
                    html.Append($"<section><h2>{E(section.Title)}</h2><pre>{E(section.Content)}</pre></section>");
                return Page(html.ToString(), board.Snapshot, false);
            }
            catch (ArgumentException ex) { return Results.BadRequest(ex.Message); }
        });
        endpoints.MapPost("/tickets/{id}/operations", async (string id, HttpContext context, IBoardApi api) =>
        {
            try
            {
                await context.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context);
                var form = await context.Request.ReadFormAsync();
                api.Execute(id, new(form["action"].ToString(), form["target"].ToString(), form["reason"].ToString(),
                    form["authorization"].ToString(), string.IsNullOrWhiteSpace(form["session"]) ? null : form["session"].ToString()));
                return Results.Redirect("/tickets/" + Uri.EscapeDataString(id));
            }
            catch (AntiforgeryValidationException) { return Results.BadRequest("Invalid form token."); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
            { return Results.Redirect("/tickets/" + Uri.EscapeDataString(id) + "?error=" + Uri.EscapeDataString(ex.Message)); }
        });
    }

    private static readonly string[] Statuses = ["new", "ready", "in_progress", "processed", "in_review", "accepted", "failed", "rejected", "interrupted", "on_hold", "cancelled"];
    private static string E(string? text) => WebUtility.HtmlEncode(text ?? "");
    private static IResult Page(string body, BoardSnapshot snapshot, bool refreshBoard)
    {
        var manual = snapshot.ManualOperations;
        var delegationBanner = string.Join(" / ", snapshot.Delegations ?? []);
        var banner = manual.Length == 0 ? "" : $"未確認の手動操作: {manual.Length}件 / " + string.Join(", ", manual.Select(m => m.TicketId + " " + m.EventId));
        return Results.Content("<!doctype html><html lang=ja><meta charset=utf-8><title>Nyajesty</title>" +
            "<style>body{font:15px system-ui;margin:20px}#manual{position:sticky;top:0;background:#ffe58a;padding:12px;z-index:1}.board{display:flex;gap:12px;overflow:auto}.board section{min-width:230px;background:#eee;padding:8px}article{background:white;padding:10px;margin:8px 0}pre{white-space:pre-wrap;overflow-wrap:anywhere}form{margin:12px 0}button,input,select{margin:4px}strong,[role=alert]{color:#a30}</style>" +
            $"<div id=delegations role=status>{E(delegationBanner)}</div>" +
            $"<div id=manual role=alert {(manual.Length == 0 ? "hidden" : "")}>{E(banner)}</div>" + "<nav><a href='/'>ボード</a> / <a href='/consultation'>相談</a> / <a href='/handoff'>交代支援</a> / <a href='/doctor'>Doctor</a></nav>" + body +
            "<script>let previous=JSON.stringify(" + JsonSerializer.Serialize(snapshot.Cards, new JsonSerializerOptions(JsonSerializerDefaults.Web)) + ");" +
            "setInterval(async()=>{try{const r=await fetch('/api/board');if(!r.ok)return;const s=await r.json();document.getElementById('delegations').textContent=(s.delegations||[]).join(' / ');const b=document.getElementById('manual');b.hidden=!s.manualOperations.length;b.textContent='未確認の手動操作: '+s.manualOperations.length+'件 / '+s.manualOperations.map(m=>m.ticketId+' '+m.eventId).join(', ');" +
            (refreshBoard ? "const next=JSON.stringify(s.cards);if(next!==previous&&!document.activeElement.closest('form'))location.reload();" : "") +
            "}catch{}} ,1000);</script></html>", "text/html; charset=utf-8");
    }
}
