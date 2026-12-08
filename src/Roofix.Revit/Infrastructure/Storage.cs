using System.Text.Json;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Roofix.Core.Settings;

namespace Roofix.Revit.Infrastructure;

/// <summary>Lote: um conjunto gerado por uma ferramenta sobre um telhado. Guardado no projeto.</summary>
public sealed class LotRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Tool { get; set; }
    public string RoofId { get; set; }
    public string RoofName { get; set; }
    public DateTime Created { get; set; } = DateTime.Now;
    public DateTime Updated { get; set; } = DateTime.Now;
    /// <summary>Modelo completo (JSON) usado na geração, para regenerar com os mesmos parâmetros.</summary>
    public string TemplateJson { get; set; }
    /// <summary>Pontos indicados (m), quando a ferramenta pede pontos.</summary>
    public List<double[]> Points { get; set; } = new();
    public double BaseZ { get; set; } = double.NaN;
    /// <summary>Chave do elemento → UniqueId do DirectShape.</summary>
    public Dictionary<string, string> Elements { get; set; } = new();
    /// <summary>Chave → UniqueId de elementos nativos (paredes, aberturas, telhados).</summary>
    public Dictionary<string, string> Natives { get; set; } = new();
    public Dictionary<string, string> Summary { get; set; } = new();
    public int Errors { get; set; }
    public int Warnings { get; set; }
    /// <summary>Resultado compacto (quantitativos, dados das peças) em JSON.</summary>
    public string ResultJson { get; set; }
    public string Label => $"{Tool} · {RoofName}";
}

public sealed class ProjectData
{
    public List<LotRecord> Lots { get; set; } = new();
    public string TemplateJson { get; set; }
    public string OfficeRules { get; set; } = "";
    public string LastTakeoffJson { get; set; }
}

/// <summary>Extensible Storage: dados por elemento e dados do projeto (DataStorage "Roofix").</summary>
public static class Storage
{
    static readonly Guid ElementSchemaId = new("6C3E0F55-7B3B-4E3C-9A2B-6E0B8F2A9101");
    static readonly Guid ProjectSchemaId = new("6C3E0F55-7B3B-4E3C-9A2B-6E0B8F2A9102");
    const string Vendor = "ROOFIX";

    static Schema ElementSchema()
    {
        var s = Schema.Lookup(ElementSchemaId);
        if (s != null) return s;
        var b = new SchemaBuilder(ElementSchemaId);
        b.SetSchemaName("RoofixElemento");
        b.SetVendorId(Vendor);
        b.SetReadAccessLevel(AccessLevel.Public);
        b.SetWriteAccessLevel(AccessLevel.Public);
        b.AddSimpleField("Lot", typeof(string));
        b.AddSimpleField("Key", typeof(string));
        b.AddSimpleField("Hash", typeof(string));
        b.AddSimpleField("Locked", typeof(string));
        return b.Finish();
    }

    static Schema ProjectSchema()
    {
        var s = Schema.Lookup(ProjectSchemaId);
        if (s != null) return s;
        var b = new SchemaBuilder(ProjectSchemaId);
        b.SetSchemaName("RoofixProjeto");
        b.SetVendorId(Vendor);
        b.SetReadAccessLevel(AccessLevel.Public);
        b.SetWriteAccessLevel(AccessLevel.Public);
        b.AddSimpleField("Data", typeof(string));
        return b.Finish();
    }

    public sealed record ElementTag(string Lot, string Key, string Hash, bool Locked);

    public static ElementTag Read(Element e)
    {
        if (e == null || !e.IsValidObject) return null;
        var s = Schema.Lookup(ElementSchemaId);
        if (s == null) return null;
        var ent = e.GetEntity(s);
        if (ent == null || !ent.IsValid()) return null;
        return new ElementTag(ent.Get<string>("Lot"), ent.Get<string>("Key"), ent.Get<string>("Hash"), ent.Get<string>("Locked") == "1");
    }

    public static void Write(Element e, string lot, string key, string hash, bool locked)
    {
        var ent = new Entity(ElementSchema());
        ent.Set("Lot", lot ?? "");
        ent.Set("Key", key ?? "");
        ent.Set("Hash", hash ?? "");
        ent.Set("Locked", locked ? "1" : "");
        e.SetEntity(ent);
    }

    public static void SetLocked(Element e, bool locked)
    {
        var t = Read(e);
        if (t == null) return;
        Write(e, t.Lot, t.Key, t.Hash, locked);
    }

    static readonly JsonSerializerOptions Opt = new() { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };

    static DataStorage FindStorage(Document doc)
    {
        var s = Schema.Lookup(ProjectSchemaId);
        if (s == null) return null;
        foreach (var ds in new FilteredElementCollector(doc).OfClass(typeof(DataStorage)).Cast<DataStorage>())
        {
            var ent = ds.GetEntity(s);
            if (ent != null && ent.IsValid()) return ds;
        }
        return null;
    }

    public static ProjectData Load(Document doc)
    {
        try
        {
            var ds = FindStorage(doc);
            if (ds == null) return new ProjectData();
            var json = ds.GetEntity(Schema.Lookup(ProjectSchemaId)).Get<string>("Data");
            return string.IsNullOrWhiteSpace(json) ? new ProjectData() : JsonSerializer.Deserialize<ProjectData>(json, Opt) ?? new ProjectData();
        }
        catch { return new ProjectData(); }
    }

    /// <summary>Grava os dados do projeto (deve ser chamado dentro de uma transação).</summary>
    public static void Save(Document doc, ProjectData data)
    {
        var ds = FindStorage(doc) ?? DataStorage.Create(doc);
        try { ds.Name = "Roofix"; } catch { }
        var ent = new Entity(ProjectSchema());
        ent.Set("Data", JsonSerializer.Serialize(data, Opt));
        ds.SetEntity(ent);
    }

    public static CoverTemplate Template(ProjectData d) =>
        string.IsNullOrWhiteSpace(d?.TemplateJson) ? new CoverTemplate() : CoverTemplate.FromJson(d.TemplateJson);
}
