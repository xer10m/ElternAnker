using System.Text.Json.Serialization;

namespace ElternAnker.Infrastructure.Domain;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ChunkDomain
{
    Child
}
