using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace QBU202;

// Late second pass: removes the MFMD suppressor from the extra short (8") and short (12") barrels AFTER other mods
// have added their parts. ExtraSlots.cs runs at PostLoad, so anything a mod appends later gets past its excludeNames.
[Injectable(TypePriority = OnLoadOrder.PostLoad + 100000)]
public class QBU202MuzzleCleanup(TemplateTable templateTable, LocaleTable localeTable) : IOnLoad
{
    private static readonly string[] Barrels = { "6c4d2a7e9f1b4c3053e0a009", "6c4d2a7e9f1b4c3053e0a00a" };
    private const string QbuBrake = "6c4d2a7e9f1b4c3053e0a00f";
    private const string Query = "MFMD";

    private System.Collections.IDictionary? _locales;
    private Dictionary<string, string>? _en;

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        try { Run(); }
        catch (Exception e) { Console.WriteLine("[QBU202 cleanup] failed: " + e); }
        return Task.CompletedTask;
    }

    private void Run()
    {
        _locales = localeTable.GetType().GetProperty("Global")?.GetValue(localeTable) as System.Collections.IDictionary;
        var lazy = _locales?["en"];
        _en = lazy?.GetType().GetProperty("Value")?.GetValue(lazy) as Dictionary<string, string>;

        foreach (var barrel in Barrels)
        {
            if (!templateTable.Items.TryGetValue(new MongoId(barrel), out var item) || item?.Properties?.Slots == null) continue;
            foreach (var slot in item.Properties.Slots)
            {
                if (slot.Name != "mod_muzzle" || slot.Properties?.Filters == null) continue;
                foreach (var filter in slot.Properties.Filters)
                {
                    if (filter.Filter == null) continue;
                    foreach (var id in filter.Filter.ToList())
                    {
                        var direct = IsMfmd(id);
                        var through = !direct && Accepts(id, new HashSet<MongoId>());
                        if (through && id.ToString() == QbuBrake)
                        {
                            Console.WriteLine("[QBU202 cleanup] the QBU brake itself accepts an MFMD; left in place");
                            continue;
                        }
                        if (!direct && !through) continue;
                        filter.Filter.Remove(id);
                        Console.WriteLine($"[QBU202 cleanup] removed {id} from barrel {barrel}");
                    }
                }
            }
        }
    }

    private bool IsMfmd(MongoId id)
    {
        if (templateTable.Items.TryGetValue(id, out var it) && it?.Name != null &&
            it.Name.Contains(Query, StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var field in new[] { " Name", " ShortName" })
            if (_en != null && _en.TryGetValue(id + field, out var v) && v != null &&
                v.Contains(Query, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    // true if an MFMD can be mounted somewhere on top of this muzzle device
    private bool Accepts(MongoId id, HashSet<MongoId> seen)
    {
        if (!seen.Add(id) || !templateTable.Items.TryGetValue(id, out var it) || it?.Properties?.Slots == null) return false;
        foreach (var slot in it.Properties.Slots)
            foreach (var filter in slot.Properties?.Filters ?? [])
                foreach (var child in filter.Filter ?? [])
                    if (IsMfmd(child) || Accepts(child, seen)) return true;
        return false;
    }
}
