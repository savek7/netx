using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Tools.Http.Errors;

public sealed class JsonPropertyPathMapper(Type requestType, JsonSerializerOptions serializerOptions)
{
    private readonly Type requestType = requestType;
    private readonly JsonSerializerOptions serializerOptions = serializerOptions;

    public string Map(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        string[] segments = path.Split('.');
        Type? currentType = requestType;
        for (int i = 0; i < segments.Length && currentType is not null; i++)
        {
            string segment = segments[i];
            int indexStart = segment.IndexOf('[', StringComparison.Ordinal);
            string memberName = indexStart < 0 ? segment : segment[..indexStart];
            JsonTypeInfo contract = serializerOptions.GetTypeInfo(currentType);
            if (contract.Kind == JsonTypeInfoKind.Enumerable && indexStart >= 0)
            {
                segments[i] = segment[indexStart..];
            }
            else
            {
                JsonPropertyInfo? property = contract.Properties.FirstOrDefault(candidate =>
                    candidate.AttributeProvider is MemberInfo member && member.Name == memberName)
                    ?? contract.Properties.FirstOrDefault(candidate => candidate.Name == memberName);
                if (property is null)
                {
                    break;
                }

                segments[i] = property.Name + (indexStart < 0 ? "" : segment[indexStart..]);
                currentType = property.PropertyType;
            }

            while (indexStart >= 0 && currentType is not null)
            {
                currentType = GetElementType(currentType);
                indexStart = segment.IndexOf('[', indexStart + 1);
            }
        }

        return string.Join('.', segments);
    }

    private static Type? GetElementType(Type collectionType)
    {
        if (collectionType.IsArray)
        {
            return collectionType.GetElementType();
        }

        Type? enumerable = collectionType.GetInterfaces().Append(collectionType).FirstOrDefault(type =>
            type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>));
        return enumerable?.GetGenericArguments()[0];
    }
}
