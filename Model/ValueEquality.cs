using System.Collections;

namespace Model;

/// <summary>Compares values by their content, including lists and dictionaries, which C# compares by reference.</summary>
public static class ValueEquality
{
    public static bool Same<T>(T a, T b)
    {
        return (a, b) switch
        {
            (Array first, Array second) => first.Length == second.Length && first.Cast<object?>().SequenceEqual(second.Cast<object?>()),
            (Dictionary<string, string> first, Dictionary<string, string> second) => first.Count == second.Count
                && first.All(entry => second.TryGetValue(entry.Key, out string? value) && value == entry.Value),
            _ => EqualityComparer<T>.Default.Equals(a, b)
        };
    }

    public static int Hash<T>(T value)
    {
        HashCode hash = new();
        switch (value)
        {
            case Dictionary<string, string> dictionary:
                // entries have no order, so the size has to do
                hash.Add(dictionary.Count);
                break;
            case IEnumerable list and not string:
                foreach (object? item in list)
                {
                    hash.Add(item);
                }
                break;
            default:
                hash.Add(value);
                break;
        }
        return hash.ToHashCode();
    }

    /// <summary>A copy that does not change when the list or dictionary in the original is changed.</summary>
    public static T Copy<T>(T value)
    {
        return value switch
        {
            Array array => (T)array.Clone(),
            Dictionary<string, string> dictionary => (T)(object)new Dictionary<string, string>(dictionary),
            _ => value
        };
    }
}
