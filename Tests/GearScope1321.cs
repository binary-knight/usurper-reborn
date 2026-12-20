using System;
using System.Collections.Generic;
using System.Reflection;
using UsurperRemake;

namespace UsurperReborn.Tests;

// Use only inside SharedGameSingletons. Tests add dynamic items in a private catalog.
internal sealed class GearScope1321 : IDisposable
{
    private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Static;
    private readonly FieldInfo catalog = typeof(EquipmentDatabase).GetField("_allEquipment", Flags)!;
    private readonly FieldInfo next = typeof(EquipmentDatabase).GetField("_nextDynamicId", Flags)!;
    private readonly Dictionary<int, Equipment> original;
    private readonly int previous;

    public GearScope1321()
    {
        EquipmentDatabase.GetDynamicEquipment();
        original = (Dictionary<int, Equipment>)catalog.GetValue(null)!;
        previous = (int)next.GetValue(null)!;
        catalog.SetValue(null, new Dictionary<int, Equipment>(original));
    }

    public void Dispose()
    {
        catalog.SetValue(null, original);
        next.SetValue(null, previous);
    }
}
