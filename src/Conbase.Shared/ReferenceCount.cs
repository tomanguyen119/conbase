namespace Conbase.Shared;

/// <summary>A table that still refers to a record, with the number of rows (used to refuse a delete with a clear message).</summary>
public sealed record ReferenceCount(string TableName, long Count);
