using System.Text.Json.Serialization;

namespace ElternAnker.Infrastructure.Domain;

[JsonConverter(typeof(JsonStringEnumConverter<ChunkDomain>))]
public enum ChunkDomain
{
    Child
}
