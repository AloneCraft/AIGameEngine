using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>風で揺れる材質。計算はゲームに 1 つだけ置き、あれば上書きしない。植物ごとの色と揺れは .material.json に書く。</summary>
internal static class DccFoliageWind{
    internal const string RelativePath="Assets/Materials/DccFoliageWind.cgesurface";
    internal const string Code="""
        //@offset
        //@value Tint "色" = 0.1,0.3,0.08
        //@value Wind "風" = 0.3,0.1,1.2,0.4
        //@value Height "高さ" = 4
        // 植物の道具が書き出した、風で揺れる材質。風は、吹く向き（右、奥）に動く幅 m、速さ、むら（0 から 1）の順。
        float3 MaterialOffset(MaterialInputs m)
        {
            float rise = saturate(m.LocalPosition.y / max(Height.x, 0.01));
            float phase = m.Time * Wind.z + dot(m.WorldPosition.xz, float2(0.13, 0.17));
            float gust = saturate(Wind.w);
            float lean = lerp(0.8, 0.35, gust) + lerp(0.1, 0.45, gust) * sin(phase) + 0.1 * sin(phase * 2.7 + 1.3);
            return float3(Wind.x, 0.0, Wind.y) * (lean * rise * rise);
        }
        void MaterialSurface(MaterialInputs m, inout MaterialOutputs o)
        {
            o.BaseColor = Tint.rgb;
            o.Roughness = 0.9;
        }

        """;

    /// <summary>1 つの部分の、色と揺れ。</summary>
    internal static string Material(DccFoliageRecipe Recipe,DccFoliageModel Model,DccMeshPart Part){
        static string Number(float Value)=>Value.ToString("0.####",CultureInfo.InvariantCulture);
        var (Sin,Cos)=MathF.SinCos(Recipe.WindDegrees*MathF.PI/180f);
        var Sway=Model.MaxWindSwayMeters;
        var Values=string.Join(';',[
            $"色={Number(Part.LinearColor.X)},{Number(Part.LinearColor.Y)},{Number(Part.LinearColor.Z)}",
            $"風={Number(Sin*Sway)},{Number(Cos*Sway)},{Number(0.7f+0.25f*Math.Max(Recipe.WindSpeedMps,0f))},{Number(Math.Clamp(Recipe.WindTurbulence,0f,1f))}",
            $"高さ={Number(Recipe.HeightMeters)}"
        ]);
        return new JsonObject{
            ["ColorR"]=Color(Part.LinearColor.X),["ColorG"]=Color(Part.LinearColor.Y),["ColorB"]=Color(Part.LinearColor.Z),
            ["Roughness"]=0.9,["Program"]=RelativePath,["ProgramValues"]=Values
        }.ToJsonString(new JsonSerializerOptions{WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping})+"\n";
    }
    private static decimal Color(float Value)=>Math.Round((decimal)Value,4);
}
