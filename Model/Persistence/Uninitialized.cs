namespace Model.Persistence;

/// <summary>Marks the constructor generated tables use for rows whose values are read from the database right after.</summary>
public sealed class Uninitialized
{
    public static readonly Uninitialized Value = new();

    private Uninitialized()
    {
    }
}
