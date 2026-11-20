using MeOwVERsE.Common.Domain;
using MeOwVERsE.Nyajesty.Consultation.Domain;

namespace MeOwVERsE.Nyajesty.Consultation.Application;

/// <summary>API for the future context preview/regenerate button and CLI.</summary>
public sealed class ContextService(IContextSource source, IContextStorage storage, IClock clock,
    MeOwVERsE.KittenKitten.Core.Application.UserLanguageService? languages = null)
{
    public const int MemoryLimit = 50;
    private readonly SemaphoreSlim gate = new(1, 1);

    private GeneratedContext? latest;
    private MeOwVERsE.KittenKitten.Core.Domain.UserLanguage? latestLanguage;

    public async Task<GeneratedContext> RegenerateAsync(CancellationToken cancellationToken = default) =>
        (await Generate(false, cancellationToken))!;

    internal Task<GeneratedContext?> RegenerateIfChangedAsync() => Generate(true, default);

    private async Task<GeneratedContext?> Generate(bool onlyChanged, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            using var lease = storage.BeginGeneration();
            var language = languages?.Refresh();
            var data = source.Read();
            if (onlyChanged && latest?.Stamp.LastEventSequence == data.LastEventSequence &&
                latest.Stamp.LastEventId == data.LastEventId && latestLanguage == language) return null;
            var stamp = new ContextStamp(clock.UtcNow, data.LastEventId, data.LastEventSequence);
            var header = $"<!-- generated_at: {stamp.GeneratedAt:O}; last_event_id: {stamp.LastEventId ?? "none"}; last_event_sequence: {stamp.LastEventSequence} -->\n" +
                "<!-- Generated from DB and MewMew. Manual edits are overwritten on regeneration. -->\n\n";
            string Page(string title, IEnumerable<string> rows) => header + "# " + title + "\n\n" + string.Join("\n", rows) + "\n";
            var memory = data.Memory.Where(m => m.SupersededBy is null).OrderByDescending(m => m.Importance)
                .ThenByDescending(m => m.CreatedAt).ThenBy(m => m.ItemId, StringComparer.Ordinal).Take(MemoryLimit);
            var files = new Dictionary<string, string>
            {
                ["00_purpose.md"] = Page("目的と原則", [
                    "MeOwVERsE は AI エージェントによる開発をチケット・検証・署名付き判定で統制する。",
                    "KittenKitten は正本、MewMew は成果物、Nyajesty は文脈と相談の窓口を担う。",
                    "証拠主義、署名と追記専用、確定したセッションID、1プロンプト1セッション、事前登録、原則直列、DDD＋オニオン、docs 規律を守る。最終受理は boss の個別承認または有効な包括委任に基づく。",
                    "正本: [MV1 概要 v1.0](../docs/MeOwVERsE_MV1_概要.md)。この版管理された要約より正本を優先する。",
                    "生成規則: [MV4 §3.2](../docs/MeOwVERsE_MV4_データ設計.md)、[MV5 §3](../docs/MeOwVERsE_MV5_プロトコル設計.md)。"]),
                ["10_status.md"] = Page("全チケットの状態", data.Status),
                ["20_decisions.md"] = Page("署名付き判定（新しい順）", data.Decisions),
                ["30_open_items.md"] = Page("未完チケットと再開点", new[] {
                    $"未確認の手動操作の有無: {(data.HasUnacknowledgedManualOperations ? "あり" : "なし")}" }.Concat(data.OpenItems)),
                ["40_next.md"] = Page("次チケットと指示書への参照", data.Next),
                ["50_memory.md"] = Page($"MemoryItem（重要度順、上限 {MemoryLimit} 件）", new[] {
                    data.MemoryStorageAvailable ? "正本: DB memory_items。置換済み項目は要約で表示。要約内の id から原文を参照可能。" : "DB memory_items は未導入。記憶の正本は未提供（0件）。" }
                    .Concat(memory.Select(m => $"- {m.Importance}: {m.Body} (id={m.ItemId}; kind={m.Kind}; source={m.SourceRef}; created_at={m.CreatedAt:O})")))
            };
            if (language?.Line is { } line) files["00_purpose.md"] += line + "\n";
            cancellationToken.ThrowIfCancellationRequested();
            storage.Publish(files);
            latestLanguage = language;
            latest = new(stamp, data.HasUnacknowledgedManualOperations, files);
            return latest;
        }
        finally { gate.Release(); }
    }

    public IReadOnlyDictionary<string, string> GetContext() => storage.Read();
}
