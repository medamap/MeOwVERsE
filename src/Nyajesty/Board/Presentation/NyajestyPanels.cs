using System.Text;
using MeOwVERsE.Nyajesty.Board.Application;
using MeOwVERsE.Nyajesty.Common.Domain;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MeOwVERsE.Nyajesty.Board.Presentation;

public static partial class NyajestyWeb
{
    private static void MapPanels(this IEndpointRouteBuilder endpoints)
    {
        foreach (var panel in new[] { "consultation", "handoff", "doctor" })
        {
            endpoints.MapGet("/" + panel, (HttpContext context, INyajestyPanelApi api, BoardReadModel board) =>
                PanelPage(panel, context, api, board));
            endpoints.MapPost("/" + panel, async (HttpContext context, INyajestyPanelApi api, BoardReadModel board) =>
            {
                try
                {
                    await context.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context);
                    var form = await context.Request.ReadFormAsync();
                    var result = await api.ExecuteAsync(panel, form.ToDictionary(p => p.Key, p => p.Value.ToString()), context.RequestAborted);
                    return PanelPage(panel, context, api, board, result);
                }
                catch (AntiforgeryValidationException) { return Results.BadRequest("Invalid form token."); }
                catch (PanelOperationException ex) { return Results.Content(ex.ErrorJson, "application/json", statusCode: 400); }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException or IOException or KeyNotFoundException or FormatException)
                { return Results.BadRequest(ex.Message); }
            });
        }
    }
    private static IResult PanelPage(string panel, HttpContext context, INyajestyPanelApi api, BoardReadModel board, string? result = null)
    {
        var snapshot = api.Read(panel);
        var token = context.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(context);
        var html = new StringBuilder($"<h1>{E(panel)}</h1>");
        string Form(string action) => $"<form method=post action='/{panel}'><input type=hidden name='{E(token.FormFieldName)}' value='{E(token.RequestToken)}'><input type=hidden name=action value='{action}'>";
        string Actor() => "<label>実行者 <select name=actor required>" + string.Join("", snapshot.Actors.Select(a => $"<option value='{E(a.Id)}'>{E(a.Name)} ({E(a.Id)})</option>")) + "</select></label>";
        if (result is not null) html.Append($"<section><h2>操作結果</h2><pre>{E(result)}</pre></section>");
        if (panel == "consultation")
        {
            html.Append(Form("regenerate")).Append("<button>文脈を再生成</button></form>");
            html.Append(Form("run_style3")).Append(Actor()).Append("<label>チケット <input name=ticket required></label><button>CLI トップに相談（スタイル3）</button></form>");
            html.Append(Form("prompt")).Append(Actor()).Append("<label>登録・承認済み proposal ID <input name=proposal required></label><button>指示パッケージを生成</button></form>");
            html.Append(Form("append_note")).Append(Actor()).Append("<label>申し送り <textarea name=body required></textarea></label><label>重要度 <select name=importance><option>Normal</option><option>Low</option><option>High</option><option>Critical</option></select></label><button>append_note</button></form>");
        }
        if (panel == "handoff")
        {
            html.Append(Form("generate")).Append(Actor()).Append("<label>チケット <input name=ticket required></label><button>handoff を生成</button></form>");
            html.Append(Form("confirm")).Append(Actor()).Append("<label>生成済みフォルダ <input name=directory required></label><label>新セッション <input name=session required></label>");
            foreach (var field in new[] { ("purpose", "目的"), ("principles", "原則"), ("resume", "再開点") })
                html.Append($"<label>{field.Item2} <textarea name='{field.Item1}' required></textarea></label>");
            html.Append("<button>理解度確認を記録</button></form>");
        }
        foreach (var operation in snapshot.ManualOperations)
            html.Append(Form("acknowledge")).Append(Actor()).Append($"<input type=hidden name=event value='{E(operation.EventId)}'><span>{E(operation.TicketId)} / {E(operation.EventId)} / {E(operation.Actor)} / {E(operation.Kind)}</span><button>確認済みにする</button></form>");
        foreach (var section in snapshot.Sections)
            html.Append($"<section><h2>{E(section.Title)}</h2><pre>{E(section.Content)}</pre></section>");
        return Page(html.ToString(), board.Snapshot, false);
    }
}
