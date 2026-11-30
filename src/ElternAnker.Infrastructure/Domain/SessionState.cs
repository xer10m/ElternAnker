using System.Text.Json.Serialization;

namespace ElternAnker.Infrastructure.Domain;

[JsonConverter(typeof(JsonStringEnumConverter<SessionState>))]
public enum SessionState
{
    CollectingContext,
    HypothesisFallback,
    DeliveringImpulse,
    Reflecting,
    AwaitingFeedback
}

