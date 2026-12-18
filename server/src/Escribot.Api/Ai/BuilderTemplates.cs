using Escribot.Api.Data.Models;

namespace Escribot.Api.Ai;

internal static class BuilderTemplates
{
    internal static readonly string[] Ids = [
        "t1-line-uk-electricity", "t1-bar-research-funding", "t1-pie-water-melbourne",
        "t1-process-lithium-recycling", "t1-map-port-haverford", "t2-opinion-pure-research",
        "t2-discussion-carfree-cities", "t2-advantages-algorithmic-work", "t2-probsol-deep-reading",
        "t2-twopart-delayed-parenthood"];

    internal static BuilderTopic Build(Prompt p, string level)
    {
        SentenceSlot Slot(string role, string starter, string simple, string medium, string advanced, params string[] words) =>
            new(role, level == "beginner" ? simple : level == "intermediate" ? medium : advanced,
                level == "beginner" ? starter : "", level == "beginner" ? words : []);
        var (first, second) = p.Category switch
        {
            "discussion" => ("Explain one view", "Weigh the opposing view"),
            "advantages" => ("Weigh the benefits", "Assess the drawbacks"),
            "problem_solution" => ("Explain the problem", "Propose a solution"),
            "two_part" => ("Answer the first question", "Answer the second question"),
            _ => ("Defend your position", "Address a counterargument")
        };
        ParagraphPlan Body(string focus) => new(focus, [
            Slot(focus, "One key factor is", "Give one reason. Avoid always and never.", "Qualify your claim with a modal.", "Frame a qualified claim through nominalisation.", "may", "often", "can"),
            Slot("Mechanism", "This happens because", "Explain why using because.", "Use a relative clause to explain the effect.", "Develop the causal chain with a participial clause.", "because", "which", "who"),
            Slot("Evidence", "One example is", "Give a specific example.", "Link an example to the claim with a subordinate clause.", "Use thematic referencing to connect evidence to the claim.", "such as", "where", "when"),
            Slot("Concession", "Although", "Show a limit to your claim.", "Balance the example against an exception.", "Integrate a concessive clause without a mechanical linker.", "although", "while", "may")]);
        var process = p.Category == "process";
        var map = p.Category == "map";
        ParagraphPlan Detail(bool early) => new(process ? early ? "Early stages" : "Later stages" :
            map ? early ? "Original layout" : "Redevelopment" : early ? "Main group" : "Contrasting group", [
            Slot(process ? "Stage sequence" : map ? "Location" : "Grouped comparison",
                process ? "The material is" : map ? "In the north" : "The figure for",
                process ? "Describe what happens in order." : map ? "Place a feature using a direction." : "Compare two values with units.",
                process ? "Sequence stages using passive verbs." : map ? "Locate a change with a relative clause." : "Compare related figures using whereas.",
                process ? "Compress a sequence with a passive participle." : map ? "Link spatial changes with precise passive constructions." : "Embed exact values in a parallel comparison.",
                process ? "after" : "while", process ? "is then" : "compared with"),
            Slot(process ? "Result" : map ? "Change" : "Key contrast", process ? "Once this is done," : map ? "The area" : "By comparison,",
                "Connect the next detail to the first.", "Vary the verb and refer back to the previous detail.", "Use a demonstrative noun phrase to synthesise related details.",
                "this", "these", "which")]);
        ParagraphPlan intro = new("Introduction", [
            Slot("Paraphrase", p.TaskType == "task1" ? "The visual shows" : "Some people believe that", "Restate the question in your own words.",
                "Change the grammatical structure while retaining meaning.", "Recast the subject through precise nominalisation.", "illustrates", "compares", "suggests")]);
        ParagraphPlan[] plans = p.TaskType == "task1" ? [
            intro, new("Macro overview", [
                Slot("Main pattern", "Overall,", "Describe the biggest feature without numbers.", "Summarise the dominant pattern without data points.", "Synthesise the defining pattern without figures or speculation.", "mainly", "most", "generally"),
                Slot("Contrast", "Another feature is", "Describe a second major feature.", "Contrast two groups or stages.", "Use subordination to foreground a decisive contrast.", "whereas", "while")]),
            Detail(true), Detail(false)] : [
            intro with { Slots = [.. intro.Slots, Slot("Thesis", "I believe that", "State your answer and why.", "State a clear position with a reason.", "Calibrate the scope of your thesis with a concession.", "because", "although")] },
            Body(first), Body(second), new("Conclusion", [Slot("Synthesis", "Taken together,", "Bring your reasons together.", "Restate your answer in fresh language.", "Synthesise both strands without a formulaic opener.", "these reasons", "suggest")])];
        return new(p.TaskType, p.Category, p.Title, p.PromptText, p.ChartSpec, plans, p.ExtractedVisualSpec);
    }
}
