using Autodesk.Revit.DB;
using Roofix.Core.Generation;

namespace Roofix.Revit.Infrastructure;

/// <summary>Parâmetros compartilhados Roofix_* para tabelas e filtros do Revit.</summary>
public static class SharedParams
{
    public const string Lote = "Roofix_Lote", Funcao = "Roofix_Funcao", Marca = "Roofix_Marca", Perfil = "Roofix_Perfil",
        Comprimento = "Roofix_Comprimento", Massa = "Roofix_Massa_kg", Material = "Roofix_Material", Utilizacao = "Roofix_Utilizacao_pct",
        Etapa = "Roofix_Etapa", Ferramenta = "Roofix_Ferramenta";

    // GUIDs fixos: o mesmo parâmetro em todos os projetos (tabelas e filtros reutilizáveis)
    static readonly (string Name, string Type, string Guid)[] Defs =
    {
        (Lote, "TEXT", "a1f0c3d2-1b11-4a6e-9c01-526f6f666901"), (Funcao, "TEXT", "a1f0c3d2-1b11-4a6e-9c01-526f6f666902"),
        (Marca, "TEXT", "a1f0c3d2-1b11-4a6e-9c01-526f6f666903"), (Perfil, "TEXT", "a1f0c3d2-1b11-4a6e-9c01-526f6f666904"),
        (Comprimento, "LENGTH", "a1f0c3d2-1b11-4a6e-9c01-526f6f666905"), (Massa, "NUMBER", "a1f0c3d2-1b11-4a6e-9c01-526f6f666906"),
        (Material, "TEXT", "a1f0c3d2-1b11-4a6e-9c01-526f6f666907"), (Utilizacao, "NUMBER", "a1f0c3d2-1b11-4a6e-9c01-526f6f666908"),
        (Etapa, "TEXT", "a1f0c3d2-1b11-4a6e-9c01-526f6f666909"), (Ferramenta, "TEXT", "a1f0c3d2-1b11-4a6e-9c01-526f6f66690a")
    };

    static void WriteFile(string path)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("# This is a Revit shared parameter file.\r\n# Do not edit manually.\r\n");
        sb.Append("*META\tVERSION\tMINVERSION\r\nMETA\t2\t1\r\n");
        sb.Append("*GROUP\tID\tNAME\r\nGROUP\t1\tRoofix\r\n");
        sb.Append("*PARAM\tGUID\tNAME\tDATATYPE\tDATACATEGORY\tGROUP\tVISIBLE\tDESCRIPTION\tUSERMODIFIABLE\tHIDEWHENNOVALUE\r\n");
        foreach (var d in Defs) sb.Append($"PARAM\t{d.Guid}\t{d.Name}\t{d.Type}\t\t1\t1\tRoofix\t1\t0\r\n");
        File.WriteAllText(path, sb.ToString(), new System.Text.UnicodeEncoding(false, true));
    }

    /// <summary>Garante os parâmetros vinculados às categorias usadas. Deve rodar dentro de uma transação.</summary>
    public static void Ensure(Document doc)
    {
        var app = doc.Application;
        var cats = new CategorySet();
        foreach (var bic in RfxCategories.All)
        {
            var c = Category.GetCategory(doc, bic);
            if (c != null && c.AllowsBoundParameters) cats.Insert(c);
        }
        if (cats.IsEmpty) return;
        var map = doc.ParameterBindings;
        var missing = Defs.Where(d => !IsBound(doc, d.Name, cats)).ToList();
        if (missing.Count == 0) return;

        var original = app.SharedParametersFilename;
        var temp = Path.Combine(Path.GetTempPath(), "Roofix_parametros.txt");
        try
        {
            WriteFile(temp);
            app.SharedParametersFilename = temp;
            var file = app.OpenSharedParameterFile();
            if (file == null) return;
            var group = file.Groups.get_Item("Roofix");
            if (group == null) return;
            foreach (var (name, _, _) in missing)
            {
                var def = group.Definitions.get_Item(name);
                if (def == null) continue;
                var binding = app.Create.NewInstanceBinding(cats);
                if (!map.Insert(def, binding, GroupTypeId.Data))
                {
                    // já existe com outras categorias: amplia
                    var existing = FindDefinition(doc, name) ?? def;
                    map.ReInsert(existing, binding, GroupTypeId.Data);
                }
            }
        }
        catch { /* parâmetros são opcionais: a geração continua sem eles */ }
        finally
        {
            try { app.SharedParametersFilename = original ?? ""; } catch { }
        }
    }

    static Definition FindDefinition(Document doc, string name)
    {
        var it = doc.ParameterBindings.ForwardIterator();
        while (it.MoveNext()) if (it.Key?.Name == name) return it.Key;
        return null;
    }

    static bool IsBound(Document doc, string name, CategorySet cats)
    {
        var it = doc.ParameterBindings.ForwardIterator();
        while (it.MoveNext())
        {
            if (it.Key?.Name != name) continue;
            if (it.Current is not ElementBinding eb) return false;
            foreach (Category c in cats) if (!eb.Categories.Contains(c)) return false;
            return true;
        }
        return false;
    }

    static void SetText(Element e, string name, string v)
    {
        var p = e.LookupParameter(name);
        if (p != null && !p.IsReadOnly && p.StorageType == StorageType.String) p.Set(v ?? "");
    }

    static void SetDouble(Element e, string name, double v)
    {
        if (double.IsNaN(v) || double.IsInfinity(v)) return;
        var p = e.LookupParameter(name);
        if (p != null && !p.IsReadOnly && p.StorageType == StorageType.Double) p.Set(v);
    }

    public static void Fill(Element e, GenElement g, string lotLabel, string tool)
    {
        SetText(e, Lote, lotLabel);
        SetText(e, Funcao, g.Role);
        SetText(e, Marca, g.Mark);
        SetText(e, Perfil, g.Profile ?? "");
        SetText(e, Material, g.MaterialName);
        SetText(e, Etapa, Core.Quantities.QuantityEngine.StageName(g.Stage));
        SetText(e, Ferramenta, tool);
        if (g.LengthM > 0) SetDouble(e, Comprimento, Conv.ToFt(g.LengthM));
        if (g.MassKg > 0) SetDouble(e, Massa, Math.Round(g.MassKg, 2));
        if (!double.IsNaN(g.Utilization)) SetDouble(e, Utilizacao, Math.Round(g.Utilization * 100, 1));
        var mark = e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
        if (mark != null && !mark.IsReadOnly && !string.IsNullOrEmpty(g.Mark)) mark.Set(g.Mark);
        var com = e.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
        if (com != null && !com.IsReadOnly) com.Set($"Roofix · {g.Name}");
    }
}
