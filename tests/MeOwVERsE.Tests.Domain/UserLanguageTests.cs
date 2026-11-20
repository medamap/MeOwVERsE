using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.Nyajesty.Consultation.Application;
using MeOwVERsE.Nyajesty.Consultation.Domain;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.Domain;

public sealed class UserLanguageTests : IDisposable
{
    public const string English = "This is the project and we should write the reports for the user with the information that you have from your work and our instructions";
    public const string Japanese = "このプロジェクトでは利用者のために日本語で説明を書きます。進捗の報告と作業の結果をわかりやすくまとめてください。必要な情報を確認してから実装を進めます。";
    private readonly string root = Path.Combine(Path.GetTempPath(), "locale-tests-" + Guid.NewGuid().ToString("N"));
    private readonly TestClock clock = new();
    public UserLanguageTests() => Directory.CreateDirectory(root);
    private ServiceProvider Provider()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IClock>(clock);
        var connection = "Data Source=" + Path.Combine(root, "project.db") + ";Pooling=False";
        services.AddTicketingSqlite(connection).AddRegistrySqlite(connection).AddContextFiles(connection, root, "MewMew");
        var p = services.BuildServiceProvider();
        var registry = p.GetRequiredService<RegistryService>();
        foreach (var (id, kind, boss) in new[] { ("boss", ActorKind.Human, true), ("worker", ActorKind.Manual, false), ("human", ActorKind.Human, false) })
            if (registry.GetActor(new(id)) is null) registry.RegisterActor(new(new(id), id, kind, clock.UtcNow, state: ActorState.Active, isBoss: boss));
        return p;
    }
    [Theory]
    [InlineData(Japanese, "ja")]
    [InlineData(English, "en")]
    [InlineData("les des une et est sont dans pour avec vous nous cette aux les des et avec pour vous nous", "fr")]
    [InlineData("der die das den dem ein eine und ist sind mit für nicht wir diese werden der die und nicht", "de")]
    [InlineData("el los las una y es son para con por del al usted nosotros este los las del con para", "es")]
    [InlineData("o os as uma e são em para com do da dos das não você nós uma são você não", "pt")]
    [InlineData("il lo gli una è sono di della per con questo questa non noi voi il gli sono della", "it")]
    [InlineData("het een en zijn voor met van op dat dit niet wij deze wordt als naar bij het zijn wij", "nl")]
    [InlineData("项目需要提供清晰完整的用户说明并记录每个工作阶段的实施结果和验证依据请在修改代码之后检查全部测试保证项目正常运行", "zh")]
    [InlineData("项目需要提供清晰完整的説明を書きます。利用者のために日本語で作業の結果と進捗をわかりやすくまとめてください。", "ja")]
    [InlineData("사용자를 위한 설명을 작성하고 작업 결과를 기록합니다 모든 변경 사항과 테스트 결과를 확인하고 프로젝트 진행 상황을 자세하게 설명합니다", "ko")]
    [InlineData("Пожалуйста напишите понятное описание проекта и расскажите пользователю о результатах работы и проведенных проверках", "ru")]
    [InlineData("يرجى كتابة شرح واضح للمشروع وتسجيل نتائج العمل والاختبارات وتقديم المعلومات المطلوبة للمستخدم باللغة المناسبة", "ar")]
    [InlineData("कृपया परियोजना के लिए स्पष्ट विवरण लिखें और उपयोगकर्ता के लिए कार्य की प्रगति तथा परीक्षण के परिणाम दर्ज करें", "hi")]
    [InlineData("Παρακαλώ γράψτε μια σαφή περιγραφή του έργου και καταγράψτε τα αποτελέσματα εργασίας και τις δοκιμές για τον χρήστη", "el")]
    [InlineData("נא לכתוב תיאור ברור של הפרויקט ולתעד את תוצאות העבודה והבדיקות ולספק למשתמש הסבר מפורט על התקדמות העבודה", "he")]
    public void DetectsSupportedLanguages(string text, string language)
    {
        var result = UserLanguageDetector.Detect([text]);
        Assert.Equal(language, result.Language);
        Assert.InRange(result.Confidence, UserLanguageDetector.MinimumConfidence, 1);
        if (language == "ja") Assert.True(result.Confidence > .9);
        Assert.Equal(result, UserLanguageDetector.Detect([text]));
        Assert.Equal(UserLanguageDetector.Detect([text, English]), UserLanguageDetector.Detect([English, text]));
    }
    [Fact]
    public void ExcludesCodeIdentifiersHashesUrlsAndTinyOrAmbiguousSamples()
    {
        Assert.Null(UserLanguageDetector.Detect(["hello"]).Language);
        Assert.Null(UserLanguageDetector.Detect([$"```text\n{English}\n```\n~~~\n{Japanese}\n~~~\n`{English}` https://example.com/the/and/is www.example.com deadbeefcafebabe 123abc foo_bar myIdentifier --project-id"]).Language);
        Assert.Null(UserLanguageDetector.Detect(["```csharp\n" + English]).Language);
        Assert.Equal("ja", UserLanguageDetector.Detect([Japanese, "the and is"]).Language);
        Assert.Null(UserLanguageDetector.Detect([new string('あ', 50), new string('Ж', 50)]).Language);
    }
    [Fact]
    public void PinsSizeMarginAndConfidenceThresholds()
    {
        Assert.Equal(40, UserLanguageDetector.MinimumScoredLetters);
        Assert.Equal(.2, UserLanguageDetector.MinimumWinnerMargin);
        Assert.Equal(.6, UserLanguageDetector.MinimumConfidence);
        Assert.Equal(3, UserLanguageDetector.MinimumLatinStopwordHits);
        Assert.Null(UserLanguageDetector.Detect([new string('あ', 39)]).Language);
        Assert.Equal("ja", UserLanguageDetector.Detect([new string('あ', 40)]).Language);
        Assert.Equal("ja", UserLanguageDetector.Detect([new string('あ', 60), new string('Ж', 40)]).Language);
        Assert.Null(UserLanguageDetector.Detect([new string('あ', 59), new string('Ж', 41)]).Language);
        Assert.Null(UserLanguageDetector.Detect(["elephant furniture elaborate imagination synthesis atmosphere"]).Language);
    }
    [Fact]
    public async Task PersistsProvenanceRefreshesOnlyChangedBossTextAndProtectsOverrides()
    {
        using var p = Provider();
        var store = p.GetRequiredService<IUserLanguageStore>();
        var service = p.GetRequiredService<UserLanguageService>();
        store.SetPlan(Japanese, new("boss"));
        var first = service.Refresh();
        Assert.Equal("ja", first.Language); Assert.Equal("detected", first.Source);
        Assert.Equal(clock.UtcNow, first.DetectedAt); Assert.Equal(1, first.Confidence);
        clock.Advance();
        await p.GetRequiredService<ContextService>().RegenerateAsync();
        Assert.Equal(first, service.Current);
        var events = p.GetRequiredService<ITicketEventStore>();
        events.Append(new(Guid.NewGuid(), clock.UtcNow, new("worker"), default, TicketEventKind.MilestoneProgressNoteUpdated, Guidance: new(Body: English)));
        events.Append(new(Guid.NewGuid(), clock.UtcNow, new("human"), default, TicketEventKind.ForceApplied, Reason: English));
        await p.GetRequiredService<ContextService>().RegenerateAsync();
        Assert.Equal(first, service.Current);
        events.Append(new(Guid.NewGuid(), clock.UtcNow, new("boss"), default, TicketEventKind.MilestoneProgressNoteUpdated, Guidance: new(Body: Japanese)));
        await p.GetRequiredService<ContextService>().RegenerateAsync();
        Assert.Equal(clock.UtcNow, service.Current.DetectedAt);
        var manual = service.Command(new("worker"), "fr");
        Assert.Equal("override", manual.Source);
        clock.Advance(); store.SetPlan(English, new("boss"));
        Assert.Equal(manual, service.Refresh(true));
        Assert.Equal(manual, service.Command(new("boss"), detect: true));
        var recomputed = service.Command(new("worker"), clearOverride: true);
        Assert.Equal("detected", recomputed.Source);
        Assert.Equal(UserLanguageDetector.Detect(store.Samples().Select(s => s.Text)).Language, recomputed.Language);
        Assert.Equal(clock.UtcNow, service.Current.DetectedAt);
        Assert.Equal(service.Current, p.GetRequiredService<IUserLanguageStore>().Read());
        Assert.Throws<InvalidOperationException>(() => service.Command(new("absent"), "ja"));
        Assert.Throws<InvalidOperationException>(() => service.Command(new("system:zipdekure"), "ja"));
        Assert.Throws<ArgumentException>(() => service.Command(new("worker"), "invalid"));
        Assert.Throws<ArgumentException>(() => service.Command(new("worker"), "en", detect: true));
        var beforeForce = service.Current; clock.Advance(); service.Command(new("worker"), detect: true);
        Assert.NotEqual(beforeForce.DetectedAt, service.Current.DetectedAt);
    }
    [Fact]
    public void CollectsOnlyHumanBossAuthoredFieldsAndImmutableInstructionSnapshots()
    {
        using var p = Provider();
        var events = p.GetRequiredService<ITicketEventStore>();
        var store = p.GetRequiredService<IUserLanguageStore>();
        var documents = p.GetRequiredService<DocumentVersionStore>();
        var mewMew = Path.Combine(root, "MewMew"); Directory.CreateDirectory(mewMew);
        foreach (var actor in new[] { "boss", "worker" })
        {
            File.WriteAllText(Path.Combine(mewMew, actor + ".md"), actor == "boss" ? Japanese : English);
            documents.Capture(actor + ".md", mewMew, new(actor), "instruction");
        }
        File.WriteAllText(Path.Combine(mewMew, "boss.md"), English);
        events.Append(new(Guid.NewGuid(), clock.UtcNow, new("boss"), default, TicketEventKind.WizardCompleted,
            Guidance: new(Body: English, Result: "確認しました", BossDecision: "approve")));
        events.Append(new(Guid.NewGuid(), clock.UtcNow, new("boss"), default, TicketEventKind.WizardPresented, Guidance: new(Body: English)));
        events.Append(new(Guid.NewGuid(), clock.UtcNow, new("worker"), default, TicketEventKind.ForceApplied, Reason: English));
        events.Append(new(Guid.NewGuid(), clock.UtcNow, new("boss"), default, TicketEventKind.StatusChanged, Reason: English));
        events.Append(new(Guid.NewGuid(), clock.UtcNow, new("boss"), default, TicketEventKind.ManualOperationAcknowledged, Reason: English));
        events.Append(new(Guid.NewGuid(), clock.UtcNow, new("boss"), default, TicketEventKind.DelegationRevoked,
            Delegation: new(new("grant", new(root, null, []), new("boss"), clock.UtcNow, null, English), English)));
        var samples = store.Samples();
        Assert.Contains(samples, s => s.Text == Japanese);
        Assert.DoesNotContain(samples, s => s.Text.Contains(English));
        Assert.Contains(samples, s => s.Text.Contains("確認しました"));
        Assert.Equal("ja", p.GetRequiredService<UserLanguageService>().Refresh().Language);
    }
    [Fact]
    public async Task ContextAndPresentationRemainByteIdenticalWhenUndeterminedAndInjectWhenDetermined()
    {
        using var p = Provider();
        var service = p.GetRequiredService<UserLanguageService>();
        var context = p.GetRequiredService<ContextService>();
        var baseline = new ContextService(p.GetRequiredService<IContextSource>(), p.GetRequiredService<IContextStorage>(), clock);
        var old = await baseline.RegenerateAsync(); var current = await context.RegenerateAsync();
        foreach (var file in old.Files) Assert.Equal(file.Value, current.Files[file.Key]);
        var guidance = p.GetRequiredService<GuidanceService>();
        guidance.DefineStrategy(new(), new("boss"));
        var juncture = guidance.Detect().First();
        Assert.Equal(guidance.Template(juncture.Kind).Body, guidance.Present(juncture.Id, new("worker")).Guidance!.Body);
        p.GetRequiredService<IUserLanguageStore>().SetPlan(Japanese, new("boss"));
        var detected = await context.RegenerateAsync();
        Assert.Equal(current.Files["00_purpose.md"].Replace("last_event_id: none; last_event_sequence: 0", $"last_event_id: {detected.Stamp.LastEventId}; last_event_sequence: {detected.Stamp.LastEventSequence}"),
            detected.Files["00_purpose.md"].Replace(service.Current.Line + "\n", ""));
        Assert.Contains("User-facing language: ja (detected from the user's own writing).", detected.Files["00_purpose.md"]);
        Assert.EndsWith(service.Current.Line, guidance.Present(juncture.Id, new("worker")).Guidance!.Body);
        service.Command(new("worker"), "de");
        Assert.Contains("User-facing language: de (set manually).", (await context.RegenerateAsync()).Files["00_purpose.md"]);
        Assert.EndsWith(service.Current.Line, guidance.Present(juncture.Id, new("worker")).Guidance!.Body);
        Assert.Equal("", new UserLanguage(null, "detected", 0, null).WorkerSection);
    }
    public void Dispose() => Directory.Delete(root, true);
    private sealed class TestClock : IClock
    {
        public DateTimeOffset UtcNow { get; private set; } = DateTimeOffset.Parse("2026-11-20T00:00:00Z");
        public long UnixTimeSeconds => UtcNow.ToUnixTimeSeconds();
        public void Advance() => UtcNow = UtcNow.AddMinutes(1);
    }
}
