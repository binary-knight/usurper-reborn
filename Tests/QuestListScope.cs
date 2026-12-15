using System.Reflection;

// The quest cap also counts deleted quests. Leave the previous list exactly as it was.
namespace UsurperReborn.Tests;

internal sealed class QuestListScope : IDisposable
{
    private static readonly FieldInfo Database = typeof(QuestSystem).GetField("questDatabase",
        BindingFlags.Static | BindingFlags.NonPublic)!;
    private readonly object? previous = Database.GetValue(null);

    internal QuestListScope() => Database.SetValue(null, new List<Quest>());
    public void Dispose() => Database.SetValue(null, previous);
}
