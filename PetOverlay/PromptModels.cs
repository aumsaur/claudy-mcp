using System.Text.Json.Serialization;

namespace PetOverlay;

public class PromptRequest
{
    // Absent (or "prompt") is an ask_user question; "summon" is the manual
    // "come on screen" request, which carries no question at all.
    [JsonPropertyName("type")]
    public string? Type { get; set; }

    // Summon only: index.js just launched this pet for it, as opposed to finding
    // one already running for the session.
    [JsonPropertyName("fresh")]
    public bool Fresh { get; set; }

    // Who the card says is asking ("Claude", "Codex"); absent means Claude.
    [JsonPropertyName("asker")]
    public string? Asker { get; set; }

    [JsonPropertyName("question")]
    public string Question { get; set; } = "";

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = "yesno";

    [JsonPropertyName("options")]
    public string[]? Options { get; set; }

    [JsonPropertyName("placeholder")]
    public string? Placeholder { get; set; }

    [JsonPropertyName("timeoutSeconds")]
    public int TimeoutSeconds { get; set; } = 300;
}

public class PromptResponse
{
    [JsonPropertyName("status")]
    public string Status { get; set; } = "cancelled";

    [JsonPropertyName("answer")]
    public string? Answer { get; set; }
}
