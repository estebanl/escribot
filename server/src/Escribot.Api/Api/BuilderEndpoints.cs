using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Escribot.Api.Ai;
using Escribot.Api.Auth;
using Escribot.Api.Common;
using Escribot.Api.Data;
using Escribot.Api.Data.Models;

namespace Escribot.Api.Api;

internal static class BuilderEndpoints
{
    private static readonly Prompt[] Catalog = [.. CuratedPromptSeed.LoadEmbedded().Select(x => x.Prompt)
        .Where(p => BuilderTemplates.Ids.Contains(p.Id))];
    // As with AiQuotaTracker the API runs on one replica. Reject duplicate actions,
    // but allow autosaves while a provider is working.
    private static readonly ConcurrentDictionary<(string, string), byte> Busy = new();
    private static IResult Missing => ApiResults.Error(404, "Builder session not found.");
    private static IResult Conflict => ApiResults.Error(409, "Your draft changed. Keep a copy of your edits and reload before continuing.");
    private static IResult NoKey => ApiResults.Error(503, "AI is unavailable. You can still write and finish your essay.");

    internal static void MapBuilder(this RouteGroupBuilder api)
    {
        api.MapGet("/pages/builder", async (HttpContext ctx, IBuilderRepository repo, IPromptRepository prompts, ISettingsRepository settings,
            UsageService usage, CancellationToken ct) =>
        {
            var account = ctx.GetSession()!.Account;
            var profile = await settings.GetOrCreateAsync(account.Id, ct);
            var summary = await usage.GetSummaryAsync(account, profile, ct);
            var uploads = (await prompts.ListVisibleAsync(account.Id, ct)).Where(p => IsUpload(p, account.Id)).OrderByDescending(p => p.CreatedAt);
            return Results.Json(new
            {
                profile.CurrentBand, summary.KeySource, summary.BuilderEssays,
                templates = Catalog.Select(p => new { p.Id, p.Title, p.Category, p.TaskType, p.PromptText, mine = false })
                    .Concat(uploads.Select(p => new { p.Id, p.Title, p.Category, p.TaskType, p.PromptText, mine = true })),
                sessions = (await repo.ListAsync(account.Id, ct)).Select(Wire.BuilderSummary)
            });
        });
        var group = api.MapGroup("/builder/sessions");
        group.MapPost("", Start);
        api.MapPost("/builder/generate", Start).OnFailure("Topic generation failed.");
        group.MapGet("/{id}", async (string id, HttpContext ctx, IBuilderRepository repo, IWritingRepository writing, IPromptRepository prompts,
            CancellationToken ct) =>
        {
            var user = ctx.GetSession()!.Account.Id;
            if (await repo.GetAsync(user, id, ct) is not { } b) return Missing;
            var result = Wire.Builder(b);
            // An uploaded Task 1 shows its image, read from the prompt so an edited image shows too.
            if (b is { Topic.TaskType: "task1", TemplateId: { } templateId } && !BuilderTemplates.Ids.Contains(templateId)
                && await prompts.GetVisibleAsync(user, templateId, ct) is { ImageUrl: { } image })
                result["topic"]!["imageUrl"] = image;
            result["graded"] = b.LinkedSessionId is { } link && (await writing.GetOwnedSessionAsync(user, link, ct))?.Status == "completed";
            return Results.Json(result);
        });
        group.MapPut("/{id}", Save);
        group.MapDelete("/{id}", async (string id, HttpContext ctx, IBuilderRepository repo, CancellationToken ct) =>
            await repo.DeleteAsync(ctx.GetSession()!.Account.Id, id, ct) ? Results.Ok() : Missing);
        group.MapPost("/{id}/{action}", Act).OnFailure("Builder action failed. Please try again.");
    }

    internal record StartInput(string Level, string? TemplateId, string? TaskType);
    internal record Change(int Revision, BuilderProgress? Progress);

    /// <summary>Whether a prompt is one the user uploaded and still has in their library.</summary>
    private static bool IsUpload(Prompt p, string userId) => p is { Source: "custom", ArchivedAt: null } && p.UserId == userId
        && p.TaskType is "task1" or "task2";

    private static async Task<IResult> Start(StartInput input, HttpContext ctx, IBuilderRepository repo, IPromptRepository prompts,
        AiAccessGuard guard, AiCompletionService ai, TimeProvider time, CancellationToken ct)
    {
        var account = ctx.GetSession()!.Account;
        var generate = ctx.Request.Path.Value!.TrimEnd('/').EndsWith("/generate", StringComparison.OrdinalIgnoreCase);
        var options = Catalog.Where(p => generate ? p.TaskType == input.TaskType : p.Id == input.TemplateId).ToArray();
        if (!generate && options.Length == 0 && input.TemplateId is { Length: > 0 } uploadId
            && await prompts.GetVisibleAsync(account.Id, uploadId, ct) is { } upload && IsUpload(upload, account.Id))
            options = [upload];
        if (options.Length == 0 || input.Level is not ("beginner" or "intermediate" or "advanced"))
            return ApiResults.Error(400, "Choose a valid topic and level.");
        if ((await repo.ListAsync(account.Id, ct)).Count >= ContentLimits.MaxBuilderEssays) return ContentLimits.BuilderLimit();
        var prompt = options[Random.Shared.Next(options.Length)];
        var topic = BuilderTemplates.Build(prompt, input.Level);
        var now = time.GetUtcNow();
        DateTimeOffset? counted = null;
        if (generate)
        {
            await using var access = await guard.GuardWithConfigAsync(account, AiRequestKind.Builder, 1, ct);
            if (access.Blocked is { } blocked) return blocked;
            if (access.Config!.Fast.ApiKey is null) return NoKey;
            topic = await BuilderAi.Ask(ai, access.Config, input.Level, "generate",
                "Generate a fresh, different topic following this exact JSON schema, task type, archetype and four paragraph structure. Include all fields, even empty starter and wordBank. Use new factual chart data for Task 1. Example: " +
                JsonSerializer.Serialize(topic, BuilderAi.Json), node => BuilderAi.ParseTopic(node, topic), ct);
            if (access.Config.KeySource == "platform") counted = now;
        }
        var work = topic.Blueprint.Select(p => new ParagraphWork([.. p.Slots.Select(_ => "")], "", null)).ToArray();
        var b = new BuilderSession($"builder-{Guid.NewGuid():N}", account.Id, input.Level, generate ? null : prompt.Id, topic,
            new(0, "sentences", work, "", null), now, now) { CountedAt = counted };
        await repo.SaveAsync(account.Id, b, CancellationToken.None);
        return Results.Json(Wire.Builder(b));
    }

    private static bool Filled(string[] values) => values.All(x => !string.IsNullOrWhiteSpace(x));
    private static bool Woven(ParagraphWork p) => Filled(p.Sentences) && !string.IsNullOrWhiteSpace(p.Text) && p.WovenFrom?.SequenceEqual(p.Sentences) == true;
    private static bool Ready(BuilderProgress p) => p.Stage == "essay" && !string.IsNullOrWhiteSpace(p.Essay)
        && p.Paragraphs.All(Woven) && p.AssembledFrom?.SequenceEqual(p.Paragraphs.Select(x => x.Text)) == true;

    internal static bool Valid(BuilderTopic topic, BuilderProgress p) =>
        p is { Index: >= 0 and < 4, Paragraphs.Length: 4, Essay.Length: <= 20000, Stage: "sentences" or "paragraph" or "essay" }
        && p.Paragraphs.Select((w, i) => w is { Text.Length: <= 4998, Sentences: not null }
            && w.Sentences.Length == topic.Blueprint[i].Slots.Length && w.Sentences.All(s => s is { Length: <= 950 })
            && (w.WovenFrom is null || w.WovenFrom.Length == w.Sentences.Length && w.WovenFrom.All(s => s is { Length: <= 950 }))).All(x => x)
        && (p.AssembledFrom is null || p.AssembledFrom.Length == 4 && p.AssembledFrom.All(s => s is { Length: <= 4998 }))
        && (p.Stage != "paragraph" || Filled(p.Paragraphs[p.Index].Sentences))
        && (p.Stage != "essay" || p.Paragraphs.All(Woven));

    // Stores the writing (the client keeps keystrokes in localStorage and sends them on a step
    // change or before an action). Validates against the document read for the update itself
    // (no separate read), and skips the Cosmos write when the writing hasn't changed.
    private static async Task<IResult> Save(string id, Change input, HttpContext ctx, IBuilderRepository repo, TimeProvider time, CancellationToken ct)
    {
        var user = ctx.GetSession()!.Account.Id;
        BuilderSession? saved = null;
        var invalid = false;
        var result = await repo.UpdateAsync(user, id, current =>
        {
            saved = null;
            var progress = input.Progress;
            invalid = progress is null || !Valid(current.Topic, progress);
            if (progress is null || invalid || current.Revision != input.Revision) return current;
            if (SameProgress(current.Progress, progress)) return saved = current;
            var checks = new Dictionary<string, BuilderCheck>(current.Checks);
            foreach (var (key, check) in current.Checks)
            {
                if (key.Length == 0) continue;
                var i = key[^1] - '0';
                var old = current.Progress;
                var changed = key == "essay" ? old.Essay != progress.Essay :
                    i is < 0 or > 3 || (key.StartsWith("sentences-", StringComparison.Ordinal)
                        ? !old.Paragraphs[i].Sentences.SequenceEqual(progress.Paragraphs[i].Sentences)
                        : old.Paragraphs[i].Text != progress.Paragraphs[i].Text);
                if (changed) checks[key] = check with { Cards = [] };
            }
            return saved = current with { Checks = checks, Revision = current.Revision + 1, UpdatedAt = time.GetUtcNow(), Progress = progress };
        }, ct);
        return result is null ? Missing : invalid ? Invalid : saved is null ? Conflict : Results.Json(Wire.Builder(saved));
    }

    private static IResult Invalid => ApiResults.Error(400, "Invalid stage or writing length.");

    // Records hold arrays, which compare by reference, so compare the serialized values.
    internal static bool SameProgress(BuilderProgress a, BuilderProgress b) =>
        JsonSerializer.Serialize(a) == JsonSerializer.Serialize(b);

    private static async Task<IResult> Act(string id, string action, Change input, HttpContext ctx, IBuilderRepository repo,
        IWritingRepository writing, IPromptRepository prompts, AiAccessGuard guard, AiCompletionService ai, AiRequestMeter meter, TimeProvider time, CancellationToken ct)
    {
        var account = ctx.GetSession()!.Account;
        var user = account.Id;
        if (!Busy.TryAdd((user, id), 0)) return ApiResults.Error(409, "Another action is running.");
        try
        {
            var b = await repo.GetAsync(user, id, ct);
            if (b is null) return Missing;
            if (input.Revision != b.Revision) return Conflict;
            var p = b.Progress;
            var now = time.GetUtcNow();
            var w = p.Paragraphs[p.Index];
            if (action is "complete" or "promote-to-exam" or "check-essay" && !Ready(p))
                return ApiResults.Error(400, "Finish weaving and assembling your essay first.");
            if (action == "complete")
            {
                var done = await repo.UpdateAsync(user, id, x => x.Revision != b.Revision ? x :
                    x with { CompletedAt = x.CompletedAt ?? now, UpdatedAt = now }, ct);
                return done is null ? Missing : done.Revision != b.Revision ? Conflict : Results.Json(Wire.Builder(done));
            }
            if (b.Imported) return ApiResults.Error(400, "Restored sessions support manual writing only.");
            if (action == "promote-to-exam")
            {
                if (p.Essay.Trim().Length < 15) return ApiResults.Error(400, "Write at least 15 characters to grade.");
                return await Promote(b, repo, writing, prompts, now, ct);
            }
            var batch = action == "check-sentences";
            var final = action == "check-essay";
            if (!final && (batch ? !Filled(w.Sentences) : action != "check-paragraph" || !Woven(w)))
                return ApiResults.Error(400, "Complete this step before checking.");
            var key = final ? "essay" : $"{p.Stage}-{p.Index}";
            if (!final && p.Stage != (batch ? "sentences" : "paragraph")) return ApiResults.Error(400, "Wrong step.");
            var text = final ? p.Essay : batch ? JsonSerializer.Serialize(w.Sentences) : w.Text;
            var hash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
            var previous = b.Checks.GetValueOrDefault(key);
            if (previous?.Hash == hash && previous.Cards.Length > 0) return Results.Json(Wire.Builder(b));
            if (previous?.Count >= (final ? 1 : batch ? 3 : 2)) return ApiResults.Error(400, "All checks for this step have been used.");
            await using var access = await guard.GuardWithConfigAsync(account, AiRequestKind.Builder, b.CountedAt is null ? 1 : 0, ct);
            if (access.Blocked is { } blocked) return blocked;
            if (access.Config!.Fast.ApiKey is null) return NoKey;
            var goal = final ? "Review cross-paragraph flow, thesis or overview alignment and exam readiness." :
                batch ? $"Give one card per sentence for paragraph index {p.Index} in order, slotId starting at 0. Check role and technique." :
                $"Check paragraph {p.Index} for cohesion, unity, thematic referencing, register and L1 interference.";
            Advice[]? cards = null;
            BuilderSession? updated = null;
            try
            {
                cards = await BuilderAi.Ask(ai, access.Config, b.Level, action.Replace('-', '_'),
                    goal + """
                     Verify figures against Task 1 data. Give phrase-level suggestions only. Return up to five cards:
                     {"cards":[{"slotId":0,"strength":"...","issue":"...","suggestion":"short phrase","vaultCandidate":{"originalText":"...","upgradedText":"...","explanation":"..."}}]}
                     Set vaultCandidate to null if unsuitable.
                     """ + ExaminerService.Untrusted("TOPIC", JsonSerializer.Serialize(b.Topic, BuilderAi.Json), 50000)
                        + ExaminerService.Untrusted("WRITING", text, 30000),
                    node => BuilderAi.ParseCards(node, batch ? w.Sentences.Length : 0), ct);
            }
            finally
            {
                if (cards is not null || meter.PlatformCalls > 0)
                {
                    updated = await repo.UpdateAsync(user, id, x =>
                    {
                        var matches = x.Revision == b.Revision && cards is not null;
                        var checks = new Dictionary<string, BuilderCheck>(x.Checks)
                        {
                            [key] = new(matches ? hash : "", (previous?.Count ?? 0) + 1, matches ? cards! : [])
                        };
                        return x with { Checks = checks, UpdatedAt = now,
                            CountedAt = x.CountedAt ?? (meter.PlatformCalls > 0 ? now : null),
                            CompletedAt = x.CompletedAt ?? (matches && final ? now : null) };
                    }, CancellationToken.None);
                }
            }
            return updated is null ? Missing : updated.Revision != b.Revision ? Conflict : Results.Json(Wire.Builder(updated));
        }
        finally { Busy.TryRemove((user, id), out _); }
    }

    private static async Task<IResult> Promote(BuilderSession b, IBuilderRepository repo, IWritingRepository writing,
        IPromptRepository prompts, DateTimeOffset now, CancellationToken ct)
    {
        var user = b.UserId;
        var sessionId = b.LinkedSessionId ?? $"exam-{b.Id}";
        var promptId = b.TemplateId ?? $"topic-{b.Id}";
        var t = b.Topic;
        var existing = await writing.GetOwnedSessionAsync(user, sessionId, ct);
        if (existing is null)
        {
            if (b.TemplateId is null)
                await prompts.SaveAsync(user, new Prompt { Id = promptId, UserId = user, Source = "ai_generated", Category = t.Archetype,
                    Topic = t.Title, Title = t.Title, TaskType = t.TaskType, PromptText = t.PromptText, ChartSpec = t.ChartSpec, CreatedAt = now }, ct);
            await writing.SaveSessionAsync(user, new WritingSession { Id = sessionId, Mode = "coach", StartedAt = now, BuilderId = b.Id,
                Task1PromptId = t.TaskType == "task1" ? promptId : null, Task2PromptId = t.TaskType == "task2" ? promptId : null }, ct);
        }
        await repo.UpdateAsync(user, b.Id, x => x with { LinkedSessionId = sessionId }, ct);
        return Results.Json(new { sessionId, promptId, graded = existing?.Status == "completed" });
    }
}
