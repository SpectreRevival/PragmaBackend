using System.Text;

namespace Generator.Reading;

public static class Names
{
    /// <summary>player_id to PlayerId</summary>
    public static string ToPascalCase(string snakeCase)
    {
        return string.Concat(snakeCase.Split('_', StringSplitOptions.RemoveEmptyEntries).Select(word => char.ToUpperInvariant(word[0]) + word[1..].ToLowerInvariant()));
    }

    /// <summary>player_id to playerId</summary>
    public static string ToCamelCase(string snakeCase)
    {
        string pascalCase = ToPascalCase(snakeCase);
        return char.ToLowerInvariant(pascalCase[0]) + pascalCase[1..];
    }

    /// <summary>The name protoc gives the C# property of a packet field.</summary>
    public static string PacketProperty(string fieldName, string messageName)
    {
        StringBuilder name = new();
        bool upper = true;
        foreach (char c in fieldName)
        {
            if (char.IsAsciiLetter(c))
            {
                name.Append(upper ? char.ToUpperInvariant(c) : c);
                upper = false;
            }
            else
            {
                if (char.IsAsciiDigit(c))
                {
                    name.Append(c);
                }
                upper = true;
            }
        }
        return name.ToString() is string result && (result == messageName || result is "Types" or "Descriptor") ? result + "_" : name.ToString();
    }
}
