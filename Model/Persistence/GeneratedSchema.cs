using Npgsql;

namespace Model.Persistence;

/// <summary>The tables and types of one project's generated classes. The generator writes one per project.</summary>
public sealed record GeneratedSchema(string Sql, Action<NpgsqlDataSourceBuilder> RegisterTypes);
