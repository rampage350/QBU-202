using System.Reflection;
using System.Text.Json;

using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services;
using SPTarkov.Server.Core.Utils.Cloners;
namespace QBU202;

// QBU202: modular rifle built from the QBU-202 part bundles (receiver, bolt, trigger, grip, stocks, barrels, handguards, mags ...).
// Clone of the SWORD Mk-18 (.338 Lapua) lower, same pipeline as the M98B mod, with its own weapon-root prefab (qbu202/weapon_qbu202.bundle, the animated rig weapon_qbu202_eft) set through Prefab / UsePrefab in db/CustomItems/qbu202.json.
// Items MUST be added before profiles load, otherwise the server aborts with
// "item(s) were added to the database after profiles loaded". OnLoadOrder.Preload is what the error message asks for.
[Injectable(TypePriority = OnLoadOrder.Preload)]
public class QBU202Mod(
    TemplateTable templateTable,
    TradersTable tradersTable,
    ICloner cloner,
    LocaleTable localeTable,
    GlobalTable globalTable,
    WTTServerCommonLib.WTTServerCommonLib wttCommon) : IOnLoad
{
    private const string Roubles = "5449016a4bdc2d6f028b456f";
    private const string Tag = "[QBU202] ";

    private sealed class Config
    {
        public string ammoCaliber { get; set; } = "Caliber556x45NATO";
        // empty = keep the vanilla caliber name (the M98B uses the vanilla .338 Lapua caliber)
        public string caliberDisplayName { get; set; } = "";
        public List<string> ammoTpls { get; set; } = new();
        // true = also allow EVERY vanilla / modded round whose Caliber equals ammoCaliber (testing: no need to list ids)
        public bool ammoByCaliber { get; set; } = true;
        // item ids whose inherited slots are emptied (the parts are clones of a rail mount; their real slots come from extraSlots.partSlots)
        public List<string> stripSlots { get; set; } = new();
        public bool addToTraders { get; set; }
        // rifle price = rifleBasePrice x tierMultipliers[loyalty level] x traderMultipliers[trader id] (default 1.0)
        public double rifleBasePrice { get; set; } = 180000;
        public Dictionary<string, double> tierMultipliers { get; set; } = new() { { "1", 1.5 }, { "2", 1.2 }, { "3", 1.0 }, { "4", 0.75 } };
        public Dictionary<string, double> traderMultipliers { get; set; } = new();
        // sell at every trader whose currency is roubles (Fence is skipped, plus anything in excludeTraderIds)
        public List<string> excludeTraderIds { get; set; } = new() { "579dc571d53a0658a154fbec" };
        // item id -> price in roubles (sold at loyalty level 1; ammo price is per round)
        public Dictionary<string, double> magazinePrices { get; set; } = new();
        public Dictionary<string, double> ammoPrices { get; set; } = new();
        // 1x1 "chip" items (the ghillie wrap and the ghillie scope cover, optional/ghillie pack): they live in the weapon's mod_ghillie /
        // mod_ghillie_scope slots (added through extraSlots in config.json). Ids that were not created (pack not installed) are skipped.
        public List<string> chips { get; set; } = new();
        // item id -> { "Ergonomics": x, "Recoil": y }; applied after the chips are reset to zero
        public Dictionary<string, Dictionary<string, double>> partStats { get; set; } = new();
        // item id -> price in roubles for extra parts sold by the traders at loyalty level 2 (ghillie items, the M98B bipod mount ...)
        public Dictionary<string, double> partPrices { get; set; } = new();
        // Per-trader rifle / build prices, loyalty level -> roubles. When this is not empty it REPLACES rifleBasePrice / tierMultipliers /
        // traderMultipliers for the rifle: only the traders listed here sell it. Key = trader id (the "name" field is just a label).
        //   "rifle"   = the bare M98B
        //   "presets" = every build in "presets" below, each sold at these prices
        // Magazines, parts and ammo still follow magazinePrices / partPrices / ammoPrices at every rouble trader.
        public Dictionary<string, TraderOffer> traderOffers { get; set; } = new();
        // Weapon builds: registered as item presets (gunsmith build list) and sold as complete builds by the traders in traderOffers.
        public List<PresetDef> presets { get; set; } = new();
        public List<string> weapons { get; set; } = new();
        public List<string> magazines { get; set; } = new();
        public Dictionary<string, int> magazineCapacity { get; set; } = new();
        // inventory size: rifle alone = weaponWidth x weaponHeight; each magazine adds magazineExtraSizeDown rows below the rifle when attached
        public int weaponWidth { get; set; } = 6;
        public int weaponHeight { get; set; } = 1;
        public int magazineExtraSizeDown { get; set; } = 1;
        // base stats of the rifle (shown in the inspect window). muzzleVelocity 0 = keep the ammo's own speed
        public double ergonomics { get; set; } = 40;
        public double muzzleVelocity { get; set; } = 0;
        public int effectiveDistance { get; set; } = 1000;
        // slots inherited from the cloned DVL-10 that the M98B mesh already has built in
        public List<string> removeSlots { get; set; } = new() { "mod_barrel", "mod_stock" };
        // if not empty: the weapon's RequiredSlots (slots that must be filled, otherwise the gun is drawn red / not functional) are replaced by this list
        public List<string> requiredSlots { get; set; } = new();
        // the DVL-10 clone is foldable (FoldedSlot = mod_stock): the client logs "Slot with id mod_stock has not been found" once that slot is gone
        public bool disableFolding { get; set; } = true;
    }

    private sealed class TraderOffer
    {
        public string name { get; set; } = "";
        public Dictionary<string, double> rifle { get; set; } = new();
        public Dictionary<string, double> presets { get; set; } = new();
    }

    private sealed class PresetPart
    {
        public string slot { get; set; } = "";
        public string tpl { get; set; } = "";
        // empty = attached to the rifle itself; otherwise the slot name of the earlier part it sits on (first part with that slot name)
        public string parentSlot { get; set; } = "";
    }

    private sealed class PresetDef
    {
        public string id { get; set; } = "";
        public string name { get; set; } = "";
        // empty = the first entry of "weapons"
        public string weapon { get; set; } = "";
        public List<PresetPart> items { get; set; } = new();
    }

    public async Task OnLoadAsync(CancellationToken cancellationToken)
    {
        var asm = Assembly.GetExecutingAssembly();
        var dir = System.IO.Path.GetDirectoryName(asm.Location)!;
        var cfgPath = System.IO.Path.Combine(dir, "config.json");
        var cfg = File.Exists(cfgPath)
            ? JsonSerializer.Deserialize<Config>(File.ReadAllText(cfgPath)) ?? new Config()
            : new Config();

        // 1. items from db/CustomItems/*.json (weapon, magazines, bipod mount: clone, locales, handbook, flea) + bundle registration
        await wttCommon.CustomItemServiceExtended.CreateCustomItems(asm);

        // 2. caliber / chamber / magazine wiring
        try { Wire(cfg); }
        catch (Exception) { }

        // 2b. builds -> globals item presets (must exist before the traders sell them)
        try { RegisterPresets(cfg); }
        catch (Exception) { }

        // 3. trader stock
        if (cfg.addToTraders)
        {
            try { AddToTraders(cfg); }
            catch (Exception) { }
        }
    }

    private bool Get(string tpl, out TemplateItem item)
    {
        if (templateTable.Items.TryGetValue(new MongoId(tpl), out var found) && found != null) { item = found; return true; }
        item = null!;
        return false;
    }

    // Sets a numeric template property by name (reflection keeps this independent of int / int? / double? property types).
    private void SetNum(object? target, string name, double value)
    {
        if (target == null) return;
        var pi = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
        if (pi == null || !pi.CanWrite) { return; }
        var type = Nullable.GetUnderlyingType(pi.PropertyType) ?? pi.PropertyType;
        pi.SetValue(target, Convert.ChangeType(value, type));
    }

    private static void Fill(IEnumerable<Slot>? slots, IEnumerable<MongoId> ids, bool replace)
    {
        if (slots == null) return;
        foreach (var s in slots)
        {
            var filters = s.Properties?.Filters;
            if (filters == null) continue;
            foreach (var f in filters)
            {
                if (f.Filter == null) continue;
                if (replace) f.Filter.Clear();
                foreach (var id in ids) f.Filter.Add(id);
            }
        }
    }

    // Clears the folding stock inherited from the DVL-10 and drops removed slot names from RequiredSlots (reflection: property types differ between builds).
    private void DisableFolding(object p)
    {
        var t = p.GetType();
        var fold = t.GetProperty("Foldable");
        if (fold != null && fold.CanWrite && (Nullable.GetUnderlyingType(fold.PropertyType) ?? fold.PropertyType) == typeof(bool)) fold.SetValue(p, false);
        var slot = t.GetProperty("FoldedSlot");
        if (slot != null && slot.CanWrite && slot.PropertyType == typeof(string)) slot.SetValue(p, "");
        var req = t.GetProperty("RequiredSlots")?.GetValue(p) as System.Collections.IList;
        if (req != null && !req.IsReadOnly && !req.IsFixedSize)
            for (var i = req.Count - 1; i >= 0; i--)
                if (req[i] is string name && (name == "mod_stock" || name == "mod_barrel")) req.RemoveAt(i);
    }

    private static void SetRequiredSlots(object p, Config cfg)
    {
        var req = p.GetType().GetProperty("RequiredSlots")?.GetValue(p) as System.Collections.IList;
        if (req == null || req.IsReadOnly || req.IsFixedSize) return;
        for (var i = req.Count - 1; i >= 0; i--)
            if (req[i] is string name && (cfg.requiredSlots.Count > 0 || cfg.removeSlots.Contains(name))) req.RemoveAt(i);
        foreach (var n in cfg.requiredSlots) req.Add(n);
    }

    private void ApplyStats(object p, Config cfg, List<MongoId> ammo)
    {
        SetNum(p, "Ergonomics", cfg.ergonomics);
        SetNum(p, "bEffDist", cfg.effectiveDistance);

        // The "Muzzle velocity" row is ammo speed x (1 + weapon Velocity / 100), so the rifle's Velocity is worked out
        // from the speed of the default ammo (first entry of ammoTpls) to land on cfg.muzzleVelocity.
        if (cfg.muzzleVelocity > 0 && ammo.Count > 0 && templateTable.Items.TryGetValue(ammo[0], out var a) && a?.Properties != null)
        {
            var speedProp = a.Properties.GetType().GetProperty("InitialSpeed");
            var speed = speedProp?.GetValue(a.Properties) is { } sv ? Convert.ToDouble(sv) : 0;
            if (speed > 0)
            {
                var vel = Math.Round((cfg.muzzleVelocity / speed - 1.0) * 100.0, 2);
                SetNum(p, "Velocity", vel);
            }
            else { }
        }

        // The caliber row is the localisation of the caliber id; without an entry the client prints the id minus "Caliber".
        if (!string.IsNullOrEmpty(cfg.caliberDisplayName))
        {
            try { SetCaliberName(cfg); }
            catch (Exception) { }
        }
    }

    // Locale table accessed by reflection so a renamed member only logs a warning.
    private sealed class LocaleEdit(string key, string value)
    {
        public object? Apply(object? d) { if (d is IDictionary<string, string> dict) dict[key] = value; return d; }
    }

    private void SetCaliberName(Config cfg)
    {
        var global = localeTable.GetType().GetProperty("Global")?.GetValue(localeTable) as System.Collections.IDictionary;
        if (global == null)
        {
            var members = string.Join(", ", localeTable.GetType().GetProperties().Select(p => p.Name + ":" + p.PropertyType.Name));
            return;
        }
        var edit = new LocaleEdit(cfg.ammoCaliber, cfg.caliberDisplayName);
        var count = 0;
        foreach (System.Collections.DictionaryEntry de in global)
        {
            var lazy = de.Value;
            var m = lazy?.GetType().GetMethod("AddTransformer");
            if (m == null) continue;
            var dt = m.GetParameters()[0].ParameterType;
            var inv = dt.GetMethod("Invoke")!;
            var ps = inv.GetParameters();
            if (ps.Length != 1) { return; }
            var p = System.Linq.Expressions.Expression.Parameter(ps[0].ParameterType, "d");
            var call = System.Linq.Expressions.Expression.Call(System.Linq.Expressions.Expression.Constant(edit), typeof(LocaleEdit).GetMethod("Apply")!, System.Linq.Expressions.Expression.Convert(p, typeof(object)));
            var del = System.Linq.Expressions.Expression.Lambda(dt, System.Linq.Expressions.Expression.Convert(call, inv.ReturnType), p).Compile();
            m.Invoke(lazy, new object[] { del });
            count++;
        }
    }

    // Same mechanism as SetCaliberName, for any locale key (used for the slot titles of mod_ghillie and mod_ghillie_scope).
    private void SetLocale(string key, string value)
    {
        var global = localeTable.GetType().GetProperty("Global")?.GetValue(localeTable) as System.Collections.IDictionary;
        if (global == null) { return; }
        var edit = new LocaleEdit(key, value);
        var count = 0;
        foreach (System.Collections.DictionaryEntry de in global)
        {
            var lazy = de.Value;
            var m = lazy?.GetType().GetMethod("AddTransformer");
            if (m == null) continue;
            var dt = m.GetParameters()[0].ParameterType;
            var inv = dt.GetMethod("Invoke")!;
            var ps = inv.GetParameters();
            if (ps.Length != 1) return;
            var p = System.Linq.Expressions.Expression.Parameter(ps[0].ParameterType, "d");
            var call = System.Linq.Expressions.Expression.Call(System.Linq.Expressions.Expression.Constant(edit), typeof(LocaleEdit).GetMethod("Apply")!, System.Linq.Expressions.Expression.Convert(p, typeof(object)));
            var del = System.Linq.Expressions.Expression.Lambda(dt, System.Linq.Expressions.Expression.Convert(call, inv.ReturnType), p).Compile();
            m.Invoke(lazy, new object[] { del });
            count++;
        }
    }

    // The ghillie items are clones of a rail mount: strip its slots and stats so each is just a 1x1 chip that sits in mod_ghillie / mod_ghillie_scope.
    // They only exist when the optional ghillie pack is installed (optional/ghillie); otherwise they are skipped quietly.
    private void SetupChips(Config cfg)
    {
        var made = 0;
        foreach (var id in cfg.chips)
        {
            if (!Get(id, out var chip) || chip.Properties == null)
            { continue; }
            chip.Properties.Slots = new List<Slot>();
            SetNum(chip.Properties, "Width", 1);
            SetNum(chip.Properties, "Height", 1);
            SetNum(chip.Properties, "Weight", 0.01);
            SetNum(chip.Properties, "Ergonomics", 0);
            SetNum(chip.Properties, "Recoil", 0);
            SetNum(chip.Properties, "ExtraSizeLeft", 0);
            SetNum(chip.Properties, "ExtraSizeRight", 0);
            SetNum(chip.Properties, "ExtraSizeUp", 0);
            SetNum(chip.Properties, "ExtraSizeDown", 0);
            made++;
        }
        if (made > 0)
        {
            // (no custom slot titles needed: the QBU202 slots use vanilla slot names)
        }
    }

    private void Wire(Config cfg)
    {
        // Only keep ammo ids that really exist: an unknown id in a filter makes the client crash (Magazine..ctor NRE).
        var ammo = new List<MongoId>();
        foreach (var a in cfg.ammoTpls)
        {
            if (Get(a, out _)) ammo.Add(new MongoId(a));
            else { }
        }
        if (cfg.ammoByCaliber)
        {
            foreach (var kv in templateTable.Items)
            {
                var cal = Prop(kv.Value?.Properties, "Caliber")?.ToString();
                if (!string.IsNullOrEmpty(cal) && cal == cfg.ammoCaliber && !ammo.Contains(kv.Key)) ammo.Add(kv.Key);
            }
        }
        var mags = cfg.magazines.Where(m => Get(m, out _)).Select(m => new MongoId(m)).ToList();

        // A real magazine that takes .338 / 7.62 ammo, used as a source for the Cartridges slot when the cloned item has none.
        var magParent = new MongoId("5448bc234bdc2d3c308b4569");
        var ours = cfg.magazines.Select(x => new MongoId(x)).ToHashSet();
        TemplateItem? donorMag = null;
        foreach (var kv in templateTable.Items)
        {
            var it = kv.Value;
            if (it == null || ours.Contains(kv.Key) || !it.Parent.Equals(magParent)) continue;
            var f0 = it.Properties?.Cartridges?.FirstOrDefault()?.Properties?.Filters?.FirstOrDefault()?.Filter;
            if (f0 != null && f0.Any()) { donorMag = it; break; }
        }

        foreach (var m in cfg.magazines)
        {
            if (!Get(m, out var mag)) { continue; }
            if (mag.Properties == null) continue;

            var hasCart = mag.Properties.Cartridges != null && mag.Properties.Cartridges.Any();
            if (!hasCart)
            {
                if (donorMag?.Properties?.Cartridges == null) { continue; }
                var copy = cloner.Clone(donorMag.Properties.Cartridges)!;
                foreach (var slot in copy) { slot.Id = new MongoId(); slot.Parent = new MongoId(m); }
                mag.Properties.Cartridges = copy;

                foreach (var name in new[] { "ReloadMagType", "LoadUnloadModifier", "CheckTimeModifier", "CheckOverride", "MalfunctionChance",
                                             "MagAnimationIndex", "magAnimationIndex", "CanFast", "CanHit", "CanAdmin", "VisibleAmmoRangesString",
                                             "IsMagazineForStationaryWeapon", "MagazineWithBelt" })
                {
                    var pi = mag.Properties.GetType().GetProperty(name);
                    if (pi == null || !pi.CanWrite || !pi.CanRead) continue;
                    if (pi.GetValue(mag.Properties) == null) pi.SetValue(mag.Properties, pi.GetValue(donorMag.Properties));
                }
            }

            // inventory size: the magazine grows the rifle downwards by N rows while it is attached
            SetNum(mag.Properties, "ExtraSizeLeft", 0);
            SetNum(mag.Properties, "ExtraSizeRight", 0);
            SetNum(mag.Properties, "ExtraSizeUp", 0);
            SetNum(mag.Properties, "ExtraSizeDown", cfg.magazineExtraSizeDown);

            Fill(mag.Properties.Cartridges, ammo, true);
            if (cfg.magazineCapacity.TryGetValue(m, out var cap))
                foreach (var slot in mag.Properties.Cartridges!) slot.MaxCount = cap;
        }

        SetupChips(cfg);

        foreach (var id in cfg.stripSlots)
        {
            if (!Get(id, out var strip) || strip.Properties == null) { continue; }
            strip.Properties.Slots = new List<Slot>();
        }

        foreach (var (id, stats) in cfg.partStats)
        {
            if (!Get(id, out var part) || part.Properties == null) { continue; }
            foreach (var (name, value) in stats) SetNum(part.Properties, name, value);
        }

        foreach (var w in cfg.weapons)
        {
            if (!Get(w, out var gun)) { continue; }
            var p = gun.Properties!;

            // drop slots that are baked into the M98B model (inherited from the DVL-10 clone)
            if (p.Slots != null && cfg.removeSlots.Count > 0)
            {
                var before = p.Slots.Count();
                p.Slots = p.Slots.Where(sl => !cfg.removeSlots.Contains(sl.Name)).ToList();
            }
            SetRequiredSlots(p, cfg);   // removed slots leave RequiredSlots, cfg.requiredSlots (if set) replaces it
            if (cfg.disableFolding) DisableFolding(p);
            SetNum(p, "Width", cfg.weaponWidth);
            SetNum(p, "Height", cfg.weaponHeight);
            p.AmmoCaliber = cfg.ammoCaliber;
            ApplyStats(p, cfg, ammo);
            Fill(p.Chambers, ammo, true);

            foreach (var slot in p.Slots ?? Enumerable.Empty<Slot>())
                if (slot.Name == "mod_magazine") Fill(new[] { slot }, mags, true);

        }
    }

    private static object? Prop(object? o, string name) =>
        o?.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)?.GetValue(o);

    // Vanilla traders that sell for roubles. Used when the trader table cannot be enumerated.
    private static readonly string[] KnownRubleTraders =
    {
        "54cb50c76803fa8b248b4571", // Prapor
        "54cb57776803fa99248b456e", // Therapist
        "58330581ace78e27b8b10cee", // Skier
        "5ac3b934156ae10c4430e83c", // Ragman
        "5c0647fdd443bc2504c2d371"  // Jaeger
    };

    private Dictionary<string, Trader> FindTraders()
    {
        var found = new Dictionary<string, Trader>();
        var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        var members = new List<string>();
        for (var t = tradersTable.GetType(); t != null && t != typeof(object); t = t.BaseType)
        {
            foreach (var pi in t.GetProperties(flags | BindingFlags.DeclaredOnly))
            {
                members.Add(pi.Name + ":" + pi.PropertyType.Name);
                try { Collect(pi.GetValue(pi.GetIndexParameters().Length == 0 ? tradersTable : null), found); } catch { }
            }
            foreach (var fi in t.GetFields(flags | BindingFlags.DeclaredOnly))
            {
                members.Add(fi.Name + ":" + fi.FieldType.Name);
                try { Collect(fi.GetValue(tradersTable), found); } catch { }
            }
        }
        foreach (var id in KnownRubleTraders)
        {
            if (found.ContainsKey(id)) continue;
            try { var tr = tradersTable.GetTrader(new MongoId(id)); if (tr != null) found[id] = tr; } catch { }
        }
        if (found.Count == 0) { }
        return found;
    }

    private static void Collect(object? value, Dictionary<string, Trader> into)
    {
        if (value is System.Collections.IDictionary d)
        {
            foreach (System.Collections.DictionaryEntry e in d)
                if (e.Value is Trader tr && e.Key != null) into[e.Key.ToString()!] = tr;
        }
    }

    private void AddToTraders(Config cfg)
    {
        var exclude = cfg.excludeTraderIds.ToHashSet();
        foreach (var (id, trader) in FindTraders())
        {
            if (exclude.Contains(id) || trader.Assort == null) continue;
            var cur = Prop(Prop(trader, "Base"), "Currency")?.ToString() ?? "";
            var name = Prop(Prop(trader, "Base"), "Nickname")?.ToString() ?? id;
            if (!cur.Equals("RUB", StringComparison.OrdinalIgnoreCase) && !cur.Contains("rouble", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var tm = cfg.traderMultipliers.TryGetValue(id, out var m) ? m : 1.0;
            var n = 0;
            if (cfg.traderOffers.Count == 0)
            {
                foreach (var tpl in cfg.weapons)
                    foreach (var tier in cfg.tierMultipliers.OrderBy(k => int.Parse(k.Key)))
                    {
                        AddOffer(trader, tpl, int.Parse(tier.Key), Math.Round(cfg.rifleBasePrice * tier.Value * tm));
                        n++;
                    }
            }
            else if (cfg.traderOffers.TryGetValue(id, out var offer))
            {
                foreach (var tpl in cfg.weapons)
                    foreach (var (lvl, rubles) in offer.rifle)
                    {
                        AddOffer(trader, tpl, int.Parse(lvl), rubles);
                        n++;
                    }
                foreach (var def in cfg.presets)
                    foreach (var (lvl, rubles) in offer.presets)
                        if (AddPresetOffer(trader, cfg, def, int.Parse(lvl), rubles)) n++;
            }
            foreach (var mag in cfg.magazines)
                if (cfg.magazinePrices.TryGetValue(mag, out var mp)) { AddOffer(trader, mag, 1, mp); n++; }
            foreach (var kv in cfg.ammoPrices)
                if (Get(kv.Key, out _)) { AddOffer(trader, kv.Key, 2, kv.Value); n++; }
            foreach (var kv in cfg.partPrices)
                if (Get(kv.Key, out _)) { AddOffer(trader, kv.Key, 2, kv.Value); n++; }
        }
    }

    // Builds the item list of one preset: root = the rifle, then every part in config order (a part's parentSlot must name an earlier part).
    // forAssort = true gives the root the trader-stock fields (parent/slot "hideout", unlimited stock); the globals preset root has none.
    private List<Item> BuildPresetItems(PresetDef def, string weapon, bool forAssort, out MongoId rootId)
    {
        rootId = new MongoId();
        var root = new Item { Id = rootId, Template = new MongoId(weapon) };
        if (forAssort)
        {
            root.ParentId = "hideout";
            root.SlotId = "hideout";
            root.Upd = new Upd { UnlimitedCount = true, StackObjectsCount = 999999 };
        }
        var items = new List<Item> { root };
        var bySlot = new Dictionary<string, MongoId>();
        foreach (var part in def.items)
        {
            if (!Get(part.tpl, out _)) { continue; }
            var parent = rootId;
            if (!string.IsNullOrEmpty(part.parentSlot) && !bySlot.TryGetValue(part.parentSlot, out parent))
            { continue; }
            var id = new MongoId();
            items.Add(new Item { Id = id, Template = new MongoId(part.tpl), ParentId = parent.ToString(), SlotId = part.slot });
            bySlot.TryAdd(part.slot, id); // first part in a slot name wins (a scope can itself carry a mod_scope)
        }
        return items;
    }

    private static void SetAny(object target, string name, object? value)
    {
        var pi = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
        if (pi == null || !pi.CanWrite) return;
        if (value is MongoId && pi.PropertyType == typeof(string)) value = value.ToString();
        pi.SetValue(target, value);
    }

    // Adds the builds to globals.ItemPresets (reflection: the Globals / ItemPresets member types differ a little between SPT 4.x builds).
    private void RegisterPresets(Config cfg)
    {
        if (cfg.presets.Count == 0) return;
        System.Collections.IDictionary? dict = null;
        var holders = new List<object> { globalTable };
        foreach (var pi in globalTable.GetType().GetProperties())
        {
            if (pi.GetIndexParameters().Length != 0) continue;
            try { if (pi.GetValue(globalTable) is { } v) holders.Add(v); } catch { }
        }
        foreach (var h in holders)
            if (h.GetType().GetProperty("ItemPresets")?.GetValue(h) is System.Collections.IDictionary d) { dict = d; break; }
        if (dict == null)
        {
            return;
        }
        var valueType = dict.GetType().GetGenericArguments().LastOrDefault();
        if (valueType == null) { return; }

        foreach (var def in cfg.presets)
        {
            var weapon = string.IsNullOrEmpty(def.weapon) ? cfg.weapons.FirstOrDefault() : def.weapon;
            if (weapon == null || !Get(weapon, out _)) { continue; }
            var key = new MongoId(def.id);
            if (dict.Contains(key)) { continue; }
            var items = BuildPresetItems(def, weapon, false, out var rootId);
            var preset = Activator.CreateInstance(valueType)!;
            SetAny(preset, "Id", key);
            SetAny(preset, "Type", "Preset");
            SetAny(preset, "ChangeWeaponName", false);
            SetAny(preset, "Name", def.name);
            SetAny(preset, "Parent", rootId);
            SetAny(preset, "Items", items);
            SetAny(preset, "Encyclopedia", new MongoId(weapon));
            dict.Add(key, preset);
        }
    }

    private bool AddPresetOffer(Trader trader, Config cfg, PresetDef def, int loyalty, double price)
    {
        var weapon = string.IsNullOrEmpty(def.weapon) ? cfg.weapons.FirstOrDefault() : def.weapon;
        if (weapon == null || !Get(weapon, out _)) return false;
        var items = BuildPresetItems(def, weapon, true, out var rootId);
        foreach (var it in items) trader.Assort!.Items.Add(it);
        trader.Assort!.BarterScheme[rootId] = new List<List<BarterScheme>>
        {
            new() { new BarterScheme { Count = price, Template = new MongoId(Roubles) } }
        };
        trader.Assort.LoyalLevelItems[rootId] = loyalty;
        return true;
    }

    private static void AddOffer(Trader trader, string tpl, int loyalty, double price)
    {
        var id = new MongoId();
        trader.Assort!.Items.Add(new Item
        {
            Id = id,
            Template = new MongoId(tpl),
            ParentId = "hideout",
            SlotId = "hideout",
            Upd = new Upd { UnlimitedCount = true, StackObjectsCount = 999999 }
        });
        trader.Assort.BarterScheme[id] = new List<List<BarterScheme>>
        {
            new() { new BarterScheme { Count = price, Template = new MongoId(Roubles) } }
        };
        trader.Assort.LoyalLevelItems[id] = loyalty;
    }
}
