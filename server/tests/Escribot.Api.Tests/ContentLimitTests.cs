using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Escribot.Api.Api;
using Escribot.Api.Data;
using Escribot.Api.Data.Models;
using Microsoft.Extensions.DependencyInjection;

namespace Escribot.Api.Tests;

/// <summary>Per-user limits on free content: Builder essays, Vault items and writing sessions. All content is synthetic.</summary>
public class ContentLimitTests
{
    private const string Template = "t1-line-uk-electricity";

    [Fact]
    public async Task Builder_essays_stop_at_the_limit_and_a_delete_frees_a_place()
    {
        await using var factory = new ApiFactory();
        var (browser, userId) = await SignUpAsync(factory);
        BuilderSession? last = null;
        for (var i = 0; i < ContentLimits.MaxBuilderEssays; i++)
        {
            last = await SendAsync<BuilderSession>(browser, HttpMethod.Post, "/api/builder/sessions", new { templateId = Template, level = "beginner" });
        }

        var refused = await SendAsync<JsonElement>(browser, HttpMethod.Post, "/api/builder/sessions", new { templateId = Template, level = "beginner" }, HttpStatusCode.Conflict);
        Assert.Equal(ContentLimits.LimitReachedCode, refused.GetProperty("code").GetString());
        Assert.Equal(ContentLimits.MaxBuilderEssays, factory.Data.Builders[userId].Count);

        await SendAsync<JsonElement>(browser, HttpMethod.Delete, $"/api/builder/sessions/{last!.Id}");
        await SendAsync<BuilderSession>(browser, HttpMethod.Post, "/api/builder/sessions", new { templateId = Template, level = "beginner" });
    }

    [Fact]
    public async Task Vault_items_added_by_hand_stop_at_the_limit_and_each_text_is_capped()
    {
        await using var factory = new ApiFactory();
        var (browser, userId) = await SignUpAsync(factory);
        var vault = factory.Services.GetRequiredService<IVaultRepository>();
        factory.Data.Vault[userId].Clear(); // The starter Vault counts too; start from none.
        var now = DateTimeOffset.UtcNow;
        VaultItem Item(int i, string? draftId = null) => new()
        {
            Id = $"vault-seed-{i}-{draftId}", UserId = userId, ItemType = "error", Criterion = "LR", OriginalText = "a", UpgradedText = "b",
            Explanation = "c", ExampleSentence = "d", SourceDraftId = draftId, NextReviewAt = now, CreatedAt = now,
        };
        await vault.SaveManyAsync(userId, [.. Enumerable.Range(1, ContentLimits.MaxManualVaultItems - 1).Select(i => Item(i))]);
        // Items saved from a graded essay do not count.
        await vault.SaveManyAsync(userId, [.. Enumerable.Range(1, 50).Select(i => Item(i, "draft-1"))]);

        await SendAsync<JsonElement>(browser, HttpMethod.Post, "/api/vault", new { originalText = "x", upgradedText = new string('y', ContentLimits.MaxVaultText + 1) }, HttpStatusCode.BadRequest);
        await SendAsync<JsonElement>(browser, HttpMethod.Post, "/api/vault", new { originalText = "x", upgradedText = new string('y', ContentLimits.MaxVaultText) });
        var refused = await SendAsync<JsonElement>(browser, HttpMethod.Post, "/api/vault", new { originalText = "x", upgradedText = "y" }, HttpStatusCode.Conflict);
        Assert.Equal(ContentLimits.LimitReachedCode, refused.GetProperty("code").GetString());
    }

    [Fact]
    public async Task At_the_session_limit_the_oldest_empty_session_makes_room()
    {
        await using var factory = new ApiFactory();
        var (browser, userId) = await SignUpAsync(factory);
        var writing = factory.Services.GetRequiredService<IWritingRepository>();
        var start = DateTimeOffset.UtcNow.AddDays(-30);
        for (var i = 0; i < ContentLimits.MaxSessions; i++)
        {
            // The oldest two: one completed and one with a builder essay, so neither is "empty".
            await writing.SaveSessionAsync(userId, new WritingSession
            {
                Id = $"sess-seed-{i}", Mode = "coach", Status = i == 0 ? "completed" : "in_progress",
                BuilderId = i == 1 ? "builder-x" : null, StartedAt = start.AddMinutes(i),
            });
        }

        await SendAsync<JsonElement>(browser, HttpMethod.Post, "/api/sessions", new { mode = "coach" });
        var ids = (await writing.ListSessionsAsync(userId)).Select(s => s.Id).ToList();
        Assert.Equal(ContentLimits.MaxSessions, ids.Count);
        Assert.Contains("sess-seed-0", ids);
        Assert.Contains("sess-seed-1", ids);
        Assert.DoesNotContain("sess-seed-2", ids);
    }

    [Fact]
    public async Task With_no_empty_session_to_clear_a_new_session_is_refused()
    {
        await using var factory = new ApiFactory();
        var (browser, userId) = await SignUpAsync(factory);
        var writing = factory.Services.GetRequiredService<IWritingRepository>();
        for (var i = 0; i < ContentLimits.MaxSessions; i++)
        {
            await writing.SaveSessionAsync(userId, new WritingSession { Id = $"sess-seed-{i}", Mode = "coach", Status = "completed", StartedAt = DateTimeOffset.UtcNow });
        }

        var refused = await SendAsync<JsonElement>(browser, HttpMethod.Post, "/api/sessions", new { mode = "coach" }, HttpStatusCode.Conflict);
        Assert.Equal(ContentLimits.LimitReachedCode, refused.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_backup_import_cannot_take_vault_or_builder_essays_past_their_limits()
    {
        await using var factory = new ApiFactory();
        var (browser, userId) = await SignUpAsync(factory);
        var vault = factory.Services.GetRequiredService<IVaultRepository>();
        factory.Data.Vault[userId].Clear(); // The starter Vault counts too; start from none.
        var now = DateTimeOffset.UtcNow;
        await vault.SaveManyAsync(userId, [.. Enumerable.Range(1, ContentLimits.MaxManualVaultItems).Select(i => new VaultItem
        {
            Id = $"vault-seed-{i}", UserId = userId, ItemType = "error", Criterion = "LR", OriginalText = "a", UpgradedText = "b",
            Explanation = "c", ExampleSentence = "d", NextReviewAt = now, CreatedAt = now,
        })]);

        var row = new { id = "v1", itemType = "error", criterion = "LR", originalText = "a", upgradedText = "b", explanation = "c", exampleSentence = "d", nextReviewAt = "2026-11-01T00:00:00.000Z", createdAt = "2026-11-01T00:00:00.000Z" };
        var refused = await SendAsync<JsonElement>(browser, HttpMethod.Post, "/api/backup", new { data = new { vaultItems = new[] { row } } }, HttpStatusCode.Conflict);
        Assert.Equal(ContentLimits.LimitReachedCode, refused.GetProperty("code").GetString());
        Assert.Equal(ContentLimits.MaxManualVaultItems, factory.Data.Vault[userId].Count);
    }

    private static async Task<(HttpClient Browser, string UserId)> SignUpAsync(ApiFactory factory)
    {
        var browser = factory.CreateBrowser();
        using var response = await AuthEndpointTests.SignUpAsync(browser, $"limits-{Guid.NewGuid():N}@example.test", $"pw-{TestSecrets.NewSecret()}", "Limits Tester");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (browser, (await AuthEndpointTests.Json(response)).GetProperty("user").GetProperty("id").GetString()!);
    }

    private static async Task<T> SendAsync<T>(HttpClient browser, HttpMethod method, string path, object? body = null, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        using var response = await browser.SendAsync(request);
        Assert.Equal(expected, response.StatusCode);
        return typeof(T) == typeof(JsonElement) && response.Content.Headers.ContentLength == 0
            ? default!
            : (await response.Content.ReadFromJsonAsync<T>(new JsonSerializerOptions(JsonSerializerDefaults.Web)))!;
    }
}
