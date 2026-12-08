using System.Text.Json;
using System.Text.Json.Serialization;

namespace Roofix.Core.Generation;

/// <summary>Serialização compacta dos resultados (guardada no projeto junto com o lote).</summary>
public static class ResultStore
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        IncludeFields = true,
        PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(), new Vec3Converter(), new Vec2Converter() },
        PropertyNameCaseInsensitive = true
    };

    /// <summary>Cópia sem a geometria pesada (perfis, polígonos, cortes), mantendo dados de quantitativo e validação.</summary>
    public static GenResult Light(GenResult r)
    {
        var c = new GenResult { Tool = r.Tool, RoofKey = r.RoofKey };
        foreach (var e in r.Elements)
            c.Elements.Add(new GenElement
            {
                Key = e.Key, Role = e.Role, Category = e.Category, Name = e.Name, Mark = e.Mark, MaterialName = e.MaterialName, Kind = e.Kind,
                Profile = e.Profile, Start = e.Start, End = e.End, Up = e.Up, Center = e.Center, AxisX = e.AxisX, AxisY = e.AxisY,
                SizeX = e.SizeX, SizeY = e.SizeY, SizeZ = e.SizeZ, Radius = e.Radius, Thickness = e.Thickness,
                LengthM = e.LengthM, MassKg = e.MassKg, VolumeM3 = e.VolumeM3, AreaM2 = e.AreaM2, PlaneId = e.PlaneId, Group = e.Group,
                Utilization = e.Utilization, Stage = e.Stage, Color = e.Color, Items = e.Items, Data = e.Data
            });
        c.Items.AddRange(r.Items); c.Issues.AddRange(r.Issues); c.Trusses.AddRange(r.Trusses.Select(t => { var x = new TrussInfo { Index = t.Index, TypeMark = t.TypeMark, Station = t.Station, Span = t.Span, Height = t.Height, MassKg = t.MassKg, Stable = t.Stable }; return x; }));
        c.Openings.AddRange(r.Openings); c.PlaneOpenings.AddRange(r.PlaneOpenings);
        foreach (var kv in r.Summary) c.Summary[kv.Key] = kv.Value;
        foreach (var kv in r.ExtraLoads) c.ExtraLoads[kv.Key] = kv.Value;
        return c;
    }

    public static string Serialize(GenResult r) => JsonSerializer.Serialize(Light(r), Options);

    public static GenResult Deserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<GenResult>(json, Options); } catch { return null; }
    }
}

public sealed class Vec3Converter : JsonConverter<Geometry.Vec3>
{
    public override Geometry.Vec3 Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        var a = JsonSerializer.Deserialize<double[]>(ref r);
        return a == null || a.Length < 3 ? Geometry.Vec3.Zero : new Geometry.Vec3(a[0], a[1], a[2]);
    }
    public override void Write(Utf8JsonWriter w, Geometry.Vec3 v, JsonSerializerOptions o)
    {
        w.WriteStartArray(); w.WriteNumberValue(Math.Round(v.X, 6)); w.WriteNumberValue(Math.Round(v.Y, 6)); w.WriteNumberValue(Math.Round(v.Z, 6)); w.WriteEndArray();
    }
}

public sealed class Vec2Converter : JsonConverter<Geometry.Vec2>
{
    public override Geometry.Vec2 Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        var a = JsonSerializer.Deserialize<double[]>(ref r);
        return a == null || a.Length < 2 ? Geometry.Vec2.Zero : new Geometry.Vec2(a[0], a[1]);
    }
    public override void Write(Utf8JsonWriter w, Geometry.Vec2 v, JsonSerializerOptions o)
    {
        w.WriteStartArray(); w.WriteNumberValue(Math.Round(v.X, 6)); w.WriteNumberValue(Math.Round(v.Y, 6)); w.WriteEndArray();
    }
}
