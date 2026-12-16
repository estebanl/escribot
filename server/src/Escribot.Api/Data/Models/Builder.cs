using System.Text.Json;

namespace Escribot.Api.Data.Models;

public record SentenceSlot(string Role, string Technique, string Starter, string[] WordBank);
public record ParagraphPlan(string Title, SentenceSlot[] Slots);
public record BuilderTopic(string TaskType, string Archetype, string Title, string PromptText, JsonElement? ChartSpec, ParagraphPlan[] Blueprint);
public record ParagraphWork(string[] Sentences, string Text, string[]? WovenFrom);
public record BuilderProgress(int Index, string Stage, ParagraphWork[] Paragraphs, string Essay, string[]? AssembledFrom);
public record Phrase(string OriginalText, string UpgradedText, string Explanation);
public record Advice(int SlotId, string Strength, string Issue, string Suggestion, Phrase? VaultCandidate);
public record BuilderCheck(string Hash, int Count, Advice[] Cards);
public sealed record BuilderSession(string Id, string UserId, string Level, string? TemplateId, BuilderTopic Topic,
    BuilderProgress Progress, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)
{
    public int Revision { get; init; }
    public DateTimeOffset? CompletedAt { get; init; }
    public DateTimeOffset? CountedAt { get; init; }
    public string? LinkedSessionId { get; init; }
    public bool Imported { get; init; }
    public Dictionary<string, BuilderCheck> Checks { get; init; } = [];
}
