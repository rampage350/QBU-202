using System.Reflection;
using System.Text.Json;

using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils.Cloners;
namespace QBU202;

// Adds the slots the weapon builder was missing on the M98B: front / rear iron sight, the mounts (mod_mount, mod_mount_001, mod_mount_002),
// the two tactical slots and the two ghillie slots. They are the slot names of the rig nodes in Unity (weapon_m98b_container.prefab).
//
// Why they were missing: the M98B is a clone of the DVL-10 and the DVL-10 has none of them; the builder only shows slots the item declares.
//
// What each slot accepts is read from the LIVE DATABASE, so only vanilla (or other mods') parts can end up in it, nothing is hard-coded:
// the "sourceWeapons" (default: M4A1 and HK 416A5, rail rifles with the full set of iron sights and handguard mounts) are walked through all their
// slots, and every item listed in a slot called one of "fromSlots" is allowed. "categories" (optional) keeps only items under a category with
// that name (e.g. "Mount"); "extraItems" / "excludeItems" are item ids to add / remove.
//
// Runs at PostLoad like M98BMuzzleSlot, edits existing templates only (no items added).
//
// "onlyItems" (optional) makes a slot accept exactly those item ids and nothing else.
// "excludeNameContains" (optional) removes every item whose internal name contains one of the given strings, e.g. ["elcan"]. The log lists what was removed.
//
// "itemSlotFilters" (optional) sets what a slot of an ITEM (not the weapon) accepts, e.g. the bipods that fit the M98B bipod mount:
//   "itemSlotFilters": [ { "item": "<item id>", "slot": "mod_bipod", "onlyItems": [ ...ids ] } ]
//
// config.json:
//   "extraSlots": { "enabled": true, "sourceWeapons": [ ...ids ], "slots": [ { "name": "...", "fromSlots": [...], "categories": [...], "extraItems": [], "excludeItems": [] } ],
//                   "itemSlotFilters": [ ... ] }
[Injectable(TypePriority = OnLoadOrder.PostLoad)]
public class QBU202ExtraSlots(
    TemplateTable templateTable,
    LocaleTable localeTable,
    ICloner cloner) : IOnLoad
{
    private const string Tag = "[QBU202 slots] ";

    private sealed class SlotSpec
    {
        public string name { get; set; } = "";
        public List<string> fromSlots { get; set; } = new();
        public List<string> categories { get; set; } = new();
        public List<string> extraItems { get; set; } = new();
        public List<string> excludeItems { get; set; } = new();
        // items whose internal template name (the _name in items.json, e.g. "mount_all_ncstar_mpr45") CONTAINS one of these strings are removed from the slot (case-insensitive)
        public List<string> excludeNameContains { get; set; } = new();
        // if not empty, the slot accepts EXACTLY these item ids (nothing is read from the source weapons)
        public List<string> onlyItems { get; set; } = new();
        // in-game English names, searched in the WHOLE database and added to onlyItems (for parts whose id is not known)
        public List<string> findNames { get; set; } = new();
        // Names as the player sees them in game (English locale Name or ShortName, e.g. 'Keymod adapter'). Case, spaces and punctuation are ignored,
        // 'lock' counts as 'lok', and a match is 'contains'. excludeNames removes the matching items from the slot; onlyNames keeps ONLY the matching
        // items out of what the slot would otherwise accept. The log lists every item each entry matched and warns about entries that matched nothing.
        public List<string> excludeNames { get; set; } = new();
        public List<string> onlyNames { get; set; } = new();
        // Take the items from the slots of EVERY vanilla (or other mod's) weapon whose ammoCaliber contains one of these strings (case-insensitive),
        // e.g. [ "556x45", "762x51", "338", "408", "127x99" ]. The slots read are those whose name starts with fromSlotPrefix (e.g. "mod_stock":
        // mod_stock, mod_stock_000, mod_stock_001 ... on the weapon and on its buffer tubes / adapters). Our own weapons are never used as a source.
        // true = if the weapon / part already has a slot with this name, REPLACE its allowed list with the one built here (onlyItems always replaces)
        public bool replace { get; set; }
        public List<string> fromCalibers { get; set; } = new();
        public string fromSlotPrefix { get; set; } = "";
    }

    private sealed class ExtraCfg
    {
        public bool enabled { get; set; } = true;
        // M4A1, HK 416A5
        public List<string> sourceWeapons { get; set; } = new() { "5447a9cd4bdc2dbd208b4567", "5bb2475ed4351e00853264e3" };
        public List<SlotSpec> slots { get; set; } = DefaultSlots();
        public List<ItemSlotFilter> itemSlotFilters { get; set; } = new();
        // slots added to PARTS (not the weapon): the handguards' foregrip / tactical / mount / front sight slots, the barrels' muzzle slot ...
        public List<PartSlots> partSlots { get; set; } = new();
        // slot name -> value of the slot's own "Required" flag (red label in the weapon builder when the slot is empty), applied to our weapons after everything else
        public Dictionary<string, bool> slotRequired { get; set; } = new();
    }

    private sealed class PartSlots
    {
        // item ids that all get the same slots (e.g. the three barrels)
        public List<string> items { get; set; } = new();
        public List<SlotSpec> slots { get; set; } = new();
    }

    private sealed class ItemSlotFilter
    {
        public string item { get; set; } = "";
        public string slot { get; set; } = "";
        public List<string> onlyItems { get; set; } = new();
    }

    private static readonly string[] MountSlotNames =
        { "mod_mount", "mod_mount_000", "mod_mount_001", "mod_mount_002", "mod_mount_003", "mod_mount_004", "mod_mount_005" };

    private static List<SlotSpec> DefaultSlots()
    {
        var list = new List<SlotSpec>
        {
            new() { name = "mod_sight_front", fromSlots = new() { "mod_sight_front" } },
            new() { name = "mod_sight_rear",  fromSlots = new() { "mod_sight_rear" } }
        };
        foreach (var n in new[] { "mod_mount", "mod_mount_000", "mod_mount_001", "mod_mount_002", "mod_mount_003" })
            list.Add(new SlotSpec { name = n, fromSlots = MountSlotNames.ToList(), categories = new() { "Mount" } });
        return list;
    }

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        try { Run(); }
        catch (Exception) { }
        return Task.CompletedTask;
    }

    private void Run()
    {
        var dir = System.IO.Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!;
        var cfgPath = System.IO.Path.Combine(dir, "config.json");
        if (!File.Exists(cfgPath)) { return; }

        var opt = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        using var doc = JsonDocument.Parse(File.ReadAllText(cfgPath));
        var cfg = doc.RootElement.TryGetProperty("extraSlots", out var m)
            ? JsonSerializer.Deserialize<ExtraCfg>(m.GetRawText(), opt) ?? new ExtraCfg()
            : new ExtraCfg();
        if (!cfg.enabled) { return; }

        var ourWeapons = new List<string>();
        if (doc.RootElement.TryGetProperty("weapons", out var w))
            foreach (var e in w.EnumerateArray()) { var s = e.GetString(); if (!string.IsNullOrEmpty(s)) ourWeapons.Add(s); }
        if (ourWeapons.Count == 0) { return; }

        var sources = cfg.sourceWeapons.Where(s => templateTable.Items.ContainsKey(new MongoId(s))).ToList();
        foreach (var s in cfg.sourceWeapons.Except(sources)) { }
        if (sources.Count == 0) { return; }

        // walk the source weapons once per distinct set of slot names
        var built = new List<(SlotSpec spec, List<MongoId> ids)>();
        foreach (var spec in cfg.slots)
        {
            if (string.IsNullOrEmpty(spec.name)) continue;
            var found = ResolveIds(spec, sources, ourWeapons);
            if (found.Count > 0) built.Add((spec, found.ToList()));
        }

        foreach (var tpl in ourWeapons)
        {
            if (!templateTable.Items.TryGetValue(new MongoId(tpl), out var gun) || gun?.Properties == null)
            { continue; }
            foreach (var (spec, ids) in built) AddSlot(gun, tpl, spec.name, ids, spec.onlyItems.Count > 0 || spec.replace);
        }

        // part slots: same resolver, the slot is cloned from the weapon's mod_scope slot because the parts have no slots of their own
        Slot? donor = null;
        foreach (var tpl in ourWeapons)
            if (templateTable.Items.TryGetValue(new MongoId(tpl), out var g) && g?.Properties?.Slots != null)
            {
                donor = g.Properties.Slots.FirstOrDefault(sl => sl.Name == "mod_scope") ?? g.Properties.Slots.FirstOrDefault();
                if (donor != null) break;
            }
        foreach (var part in cfg.partSlots)
        {
            var specs = new List<(SlotSpec spec, List<MongoId> ids)>();
            foreach (var spec in part.slots)
            {
                if (string.IsNullOrEmpty(spec.name)) continue;
                var ids = ResolveIds(spec, sources, ourWeapons);
                if (ids.Count > 0) specs.Add((spec, ids.ToList()));
            }
            foreach (var itemId in part.items)
            {
                if (!templateTable.Items.TryGetValue(new MongoId(itemId), out var partItem) || partItem?.Properties == null) { continue; }
                foreach (var (spec, ids) in specs) AddSlot(partItem, itemId, spec.name, ids, spec.onlyItems.Count > 0 || spec.replace, donor);
            }
        }

        foreach (var f in cfg.itemSlotFilters) ApplyItemSlotFilter(f);

        // slot-level Required flag (what the builder paints red); config: extraSlots.slotRequired { "mod_stock_001": false, "mod_charge": true }
        if (cfg.slotRequired.Count > 0)
        {
            foreach (var tpl in ourWeapons)
            {
                if (!templateTable.Items.TryGetValue(new MongoId(tpl), out var wg) || wg?.Properties?.Slots == null) continue;
                foreach (var sl in wg.Properties.Slots)
                {
                    if (sl.Name == null || !cfg.slotRequired.TryGetValue(sl.Name, out var want)) continue;
                    var rp = sl.GetType().GetProperty("Required");
                    if (rp != null && rp.CanWrite && (Nullable.GetUnderlyingType(rp.PropertyType) ?? rp.PropertyType) == typeof(bool)) rp.SetValue(sl, want);
                }
            }
        }
    }

    // Works out the item ids one slot spec accepts (shared by the weapon slots and the part slots).
    private HashSet<MongoId> ResolveIds(SlotSpec spec, List<string> sources, List<string> ourWeapons)
    {
            var from = (spec.fromSlots.Count > 0 ? spec.fromSlots : new List<string> { spec.name }).ToHashSet();
            HashSet<MongoId> found;
            if (spec.fromCalibers.Count > 0) found = CollectByCaliber(spec, ourWeapons);
            else found = spec.onlyItems.Count > 0 ? new HashSet<MongoId>() : Collect(sources, from);
            var total = found.Count;
            if (spec.categories.Count > 0 && spec.onlyItems.Count == 0)
            {
                var cats = new HashSet<string>(spec.categories, StringComparer.OrdinalIgnoreCase);
                var kept = found.Where(id => templateTable.Items.TryGetValue(id, out var it) && it != null && InCategory(it, cats)).ToHashSet();
                if (kept.Count == 0 && total > 0)
                {
                }
                else found = kept;
            }
            foreach (var x in spec.onlyItems)
            {
                if (templateTable.Items.ContainsKey(new MongoId(x))) found.Add(new MongoId(x));
                else { }
            }
            foreach (var q in spec.findNames)
            {
                var hits = templateTable.Items.Keys.Where(id => NameMatches(id, q)).ToList();
                if (hits.Count == 0) { }
                else { }
                foreach (var h in hits) found.Add(h);
            }
            foreach (var x in spec.extraItems)
            {
                if (templateTable.Items.ContainsKey(new MongoId(x))) found.Add(new MongoId(x));
                else { }
            }
            if (spec.onlyNames.Count > 0)
            {
                var keep = new HashSet<MongoId>();
                foreach (var q in spec.onlyNames)
                {
                    var hits = found.Where(id => NameMatches(id, q)).ToList();
                    if (hits.Count == 0) { }
                    else { }
                    foreach (var h in hits) keep.Add(h);
                }
                found = keep;
            }
            foreach (var x in spec.excludeItems) found.Remove(new MongoId(x));
            foreach (var q in spec.excludeNames)
            {
                var hits = found.Where(id => NameMatches(id, q)).ToList();
                if (hits.Count == 0) { }
                else { }
                foreach (var h in hits) found.Remove(h);
            }
            if (spec.excludeNameContains.Count > 0)
            {
                var drop = found.Where(id => templateTable.Items.TryGetValue(id, out var it) && it?.Name != null &&
                                             spec.excludeNameContains.Any(p => it.Name.Contains(p, StringComparison.OrdinalIgnoreCase))).ToList();
                foreach (var id in drop) found.Remove(id);
            }
            if (spec.name == "mod_mount_000")
                { }
            return found;
    }

    // Replaces the allowed list of one slot of one item (ids that do not exist are skipped; if none is left the item is not touched).
    private void ApplyItemSlotFilter(ItemSlotFilter f)
    {
        if (string.IsNullOrEmpty(f.item) || string.IsNullOrEmpty(f.slot)) return;
        if (!templateTable.Items.TryGetValue(new MongoId(f.item), out var item) || item?.Properties?.Slots == null)
        { return; }
        var slot = item.Properties.Slots.FirstOrDefault(s => s.Name == f.slot);
        if (slot == null) { return; }
        var ids = new List<MongoId>();
        foreach (var x in f.onlyItems)
        {
            if (templateTable.Items.ContainsKey(new MongoId(x))) ids.Add(new MongoId(x));
            else { }
        }
        var filters = slot.Properties?.Filters?.ToList();
        if (ids.Count == 0 || filters == null || filters.Count == 0) { return; }
        for (var i = 0; i < filters.Count; i++)
        {
            if (filters[i].Filter == null) continue;
            filters[i].Filter!.Clear();
            if (i == 0) foreach (var id in ids) filters[i].Filter!.Add(id);
        }
    }

    // ---- in-game name lookup (English locale) ----
    private Dictionary<string, string>? _en;
    private bool _enTried;

    private Dictionary<string, string>? English()
    {
        if (_enTried) return _en;
        _enTried = true;
        try
        {
            var global = localeTable.GetType().GetProperty("Global")?.GetValue(localeTable) as System.Collections.IDictionary;
            var lazy = global?["en"];
            var val = lazy?.GetType().GetProperty("Value")?.GetValue(lazy);
            _en = val as Dictionary<string, string>;
            if (_en == null) { }
        }
        catch (Exception) { }
        return _en;
    }

    private static string Norm(string s) =>
        new string(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray()).Replace("lock", "lok");

    private string? LocaleText(MongoId id, string field)
    {
        var en = English();
        return en != null && en.TryGetValue(id.ToString() + " " + field, out var v) ? v : null;
    }

    private bool NameMatches(MongoId id, string query)
    {
        var q = Norm(query);
        if (q.Length == 0) return false;
        foreach (var f in new[] { "Name", "ShortName" })
        {
            var t = LocaleText(id, f);
            if (!string.IsNullOrEmpty(t) && Norm(t).Contains(q)) return true;
        }
        return false;
    }

    private string DescribeItem(MongoId id) =>
        (LocaleText(id, "Name") ?? "?") + " [" + (LocaleText(id, "ShortName") ?? "?") + "] (" + id + ")";

    // every item listed in a slot called one of 'names', anywhere in the slot trees of the given weapons
    private HashSet<MongoId> Collect(List<string> weapons, HashSet<string> names, string prefix = "")
    {
        var result = new HashSet<MongoId>();
        var seen = new HashSet<MongoId>();
        var stack = new Stack<MongoId>();
        foreach (var wtpl in weapons) stack.Push(new MongoId(wtpl));
        while (stack.Count > 0)
        {
            var id = stack.Pop();
            if (!seen.Add(id)) continue;
            if (!templateTable.Items.TryGetValue(id, out var it) || it?.Properties?.Slots == null) continue;
            foreach (var slot in it.Properties.Slots)
            {
                var wanted = slot.Name != null && (names.Contains(slot.Name) || (prefix.Length > 0 && slot.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));
                var filters = slot.Properties?.Filters;
                if (filters == null) continue;
                foreach (var f in filters)
                {
                    if (f.Filter == null) continue;
                    foreach (var cid in f.Filter)
                    {
                        stack.Push(cid);
                        if (wanted) result.Add(cid);
                    }
                }
            }
        }
        return result;
    }

    // all weapons (items with slots and an ammoCaliber) whose caliber contains one of spec.fromCalibers, then every item listed in their slots named spec.fromSlotPrefix*
    private HashSet<MongoId> CollectByCaliber(SlotSpec spec, List<string> ourWeapons)
    {
        var ours = ourWeapons.Select(x => new MongoId(x)).ToHashSet();
        var prefix = string.IsNullOrEmpty(spec.fromSlotPrefix) ? spec.name : spec.fromSlotPrefix;
        var guns = new List<string>();
        var perCaliber = new Dictionary<string, int>();
        foreach (var kv in templateTable.Items)
        {
            var it = kv.Value;
            var cal = it?.Properties?.AmmoCaliber;
            if (it == null || string.IsNullOrEmpty(cal) || ours.Contains(kv.Key) || it.Properties?.Slots == null) continue;
            if (!spec.fromCalibers.Any(c => cal.Contains(c, StringComparison.OrdinalIgnoreCase))) continue;
            guns.Add(kv.Key.ToString());
            perCaliber[cal] = perCaliber.TryGetValue(cal, out var n) ? n + 1 : 1;
        }
        foreach (var q in spec.fromCalibers)
            if (!perCaliber.Keys.Any(k => k.Contains(q, StringComparison.OrdinalIgnoreCase)))
                { }
        var result = Collect(guns, new HashSet<string>(), prefix);
        return result;
    }

    private bool InCategory(TemplateItem it, HashSet<string> cats)
    {
        var cur = it.Parent;
        for (var i = 0; i < 12; i++)
        {
            if (!templateTable.Items.TryGetValue(cur, out var n) || n == null) return false;
            if (n.Name != null && cats.Contains(n.Name)) return true;
            cur = n.Parent;
        }
        return false;
    }

    private string ChainOf(MongoId id)
    {
        var parts = new List<string>();
        var cur = id;
        for (var i = 0; i < 12; i++)
        {
            if (!templateTable.Items.TryGetValue(cur, out var n) || n == null) break;
            parts.Add(n.Name ?? "?");
            cur = n.Parent;
        }
        return string.Join(" < ", parts);
    }

    private void AddSlot(TemplateItem gun, string gunTpl, string slotName, List<MongoId> ids, bool replaceExisting, Slot? donor = null)
    {
        var p = gun.Properties!;
        var list = (p.Slots ?? Enumerable.Empty<Slot>()).ToList();
        var existing = list.FirstOrDefault(s => s.Name == slotName);
        if (existing != null)
        {
            if (!replaceExisting) { return; }
            // "onlyItems" slots: the slot the DVL-10 clone already has gets its allowed list REPLACED
            var ef = existing.Properties?.Filters?.ToList();
            if (ef == null || ef.Count == 0) { return; }
            for (var i = 0; i < ef.Count; i++)
            {
                if (ef[i].Filter == null) continue;
                ef[i].Filter!.Clear();
                if (i == 0) foreach (var id in ids) ef[i].Filter!.Add(id);
            }
            return;
        }

        // same trick as M98BMuzzleSlot: clone a slot the weapon already has (scope slot first) and rename it
        var template = list.FirstOrDefault(s => s.Name == "mod_scope") ?? list.FirstOrDefault(s => s.Name == "mod_mount") ?? list.FirstOrDefault() ?? donor;
        if (template == null) { return; }
        var slot = cloner.Clone(template)!;
        slot.GetType().GetProperty("Name")?.GetSetMethod(true)?.Invoke(slot, new object[] { slotName });
        slot.Id = new MongoId();
        slot.Parent = new MongoId(gunTpl);
        // a cloned slot must never be mandatory
        var req = slot.GetType().GetProperty("Required");
        if (req != null && req.CanWrite && (Nullable.GetUnderlyingType(req.PropertyType) ?? req.PropertyType) == typeof(bool)) req.SetValue(slot, false);

        var filters = slot.Properties?.Filters?.ToList();
        if (filters == null || filters.Count == 0) { return; }
        for (var i = 0; i < filters.Count; i++)
        {
            if (filters[i].Filter == null) continue;
            filters[i].Filter!.Clear();
            if (i == 0) foreach (var id in ids) filters[i].Filter!.Add(id);
        }
        list.Add(slot);
        p.Slots = list;
    }
}
