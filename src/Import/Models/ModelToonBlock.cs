using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json;
using CSharpGameEngine.Interchange;
using CSharpGameEngine.Rendering;
namespace CSharpGameEngine.Import.Models;
/// <summary>
/// 材質のトゥーンの陰影と輪郭線。VRM の MToon から、エンジンの段の陰影に当てはまる値だけを移す。
/// MToon の縁の光、球の画像、UV の流れは移さない。
/// </summary>
internal static class ModelToonBlock {
    private const string Schema="cge.toon/1";
    /// <summary>VRM 1.0 の <c>VRMC_materials_mtoon</c>。色はリニア。</summary>
    internal static InterchangeBlock FromMtoon(JsonElement Mtoon,Vector4 BaseColor){
        var Toony=Math.Clamp(Number(Mtoon,"shadingToonyFactor",0.9f),0f,1f);
        var Shift=Number(Mtoon,"shadingShiftFactor",0f);
        var Outline=Mtoon.TryGetProperty("outlineWidthMode",out var Mode)?Mode.GetString():"none";
        var Width=Number(Mtoon,"outlineWidthFactor",0f);
        // 画面の大きさで決める線は、遠くまで同じ太さにする値なので、およその太さに置き換える。
        Width=Outline switch{ "worldCoordinates"=>Width,"screenCoordinates"=>Width>0f?0.0015f:0f,_=>0f };
        return Block(-Shift,1f-Toony,Shade(Color(Mtoon,"shadeColorFactor",Vector3.Zero),BaseColor),Width,Color(Mtoon,"outlineColorFactor",Vector3.Zero),
            Mtoon.TryGetProperty("transparentWithZWrite",out var Depth)&&Depth.ValueKind==JsonValueKind.True);
    }
    /// <summary>VRM 0.x の <c>materialProperties</c>。色は sRGB、世界の線の太さは cm。</summary>
    internal static InterchangeBlock FromLegacyMtoon(JsonElement Material){
        Material.TryGetProperty("floatProperties",out var Floats);
        Material.TryGetProperty("vectorProperties",out var Vectors);
        var Toony=Math.Clamp(Number(Floats,"_ShadeToony",0.9f),0f,1f);
        var Shift=Number(Floats,"_ShadeShift",0f);
        var Lit=1f+(Shift-1f)*Toony;
        var Lighter=Linear(Color(Vectors,"_Color",Vector3.One));
        var Mode=(int)Number(Floats,"_OutlineWidthMode",0f);
        var Width=Mode switch{ 1=>Number(Floats,"_OutlineWidth",0f)*0.01f,2=>Number(Floats,"_OutlineWidth",0f)>0f?0.0015f:0f,_=>0f };
        // 影から明るい色への移り変わりは、内積が Shift から Lit まで。その中央が境目、半分の幅がぼかし。
        return Block((Shift+Lit)*0.5f,(Lit-Shift)*0.5f,Shade(Linear(Color(Vectors,"_ShadeColor",Vector3.One)),new(Lighter,1f)),Width,Linear(Color(Vectors,"_OutlineColor",Vector3.Zero)),
            (int)Number(Floats,"_BlendMode",0f)==3);
    }
    private static InterchangeBlock Block(float Edge,float Blur,Vector3 Shade,float Width,Vector3 Line,bool DepthWrite){
        var Values=ImmutableSortedDictionary.CreateBuilder<string,InterchangeValue>(StringComparer.Ordinal);
        void Scalar(string Key,float Value)=>Values.Add(Key,new(InterchangeValueKind.Float,new(Value,0f,0f,0f),null,null));
        void Vector(string Key,Vector3 Value)=>Values.Add(Key,new(InterchangeValueKind.Float3,new(Value,0f),null,null));
        Scalar("edge",Math.Clamp(Edge,0f,1f));
        Scalar("blur",Math.Clamp(Blur,0.001f,1f));
        Vector("shade",Vector3.Clamp(Shade,Vector3.Zero,Vector3.One));
        Scalar("outlineWidth",Math.Clamp(Width,0f,0.05f));
        Vector("outline",Vector3.Clamp(Line,Vector3.Zero,Vector3.One));
        if(DepthWrite){ Values.Add("depthWrite",new(InterchangeValueKind.Text,default,"true",null)); }
        return new(Schema,Values.ToImmutable());
    }
    /// <summary>影の色は、明るい色に掛ける割合で持つ。</summary>
    private static Vector3 Shade(Vector3 Color,Vector4 BaseColor)=>new(Color.X/MathF.Max(BaseColor.X,0.001f),Color.Y/MathF.Max(BaseColor.Y,0.001f),Color.Z/MathF.Max(BaseColor.Z,0.001f));
    /// <summary>取り込んだ材質の見せ方。透明の扱いと両面は glTF の値、陰影と輪郭線はこの追加の値から。どれも普通なら null。</summary>
    internal static StageImportedLook?Look(InterchangeMaterial Material){
        var Block=Material.Blocks.FirstOrDefault(static Block=>Block.Schema==Schema);
        var Blend=Material.AlphaMode switch{
            InterchangeAlphaMode.Mask=>StageSurfaceBlend.Masked,
            // 奥行きを書く半透明は、抜きとして描く。重なり順で裏の部品が透けて見えるのを防ぐ。
            InterchangeAlphaMode.Blend=>Block?.Values.ContainsKey("depthWrite")==true?StageSurfaceBlend.Masked:StageSurfaceBlend.Translucent,
            _=>StageSurfaceBlend.Opaque,
        };
        StageImportedToon?Toon=null;
        if(Block is not null){
            float Scalar(string Key)=>Block.Values.TryGetValue(Key,out var Value)?Value.Number.X:throw new InvalidDataException("IMP146: invalid toon field "+Key);
            Vector3 Vector(string Key){
                if(!Block.Values.TryGetValue(Key,out var Value)){ throw new InvalidDataException("IMP146: invalid toon field "+Key); }
                return new(Value.Number.X,Value.Number.Y,Value.Number.Z);
            }
            Toon=new(Scalar("edge"),Scalar("blur"),Vector("shade"),Scalar("outlineWidth"),Vector("outline"));
        }
        if(Blend==StageSurfaceBlend.Opaque&&!Material.DoubleSided&&Toon is null){ return null; }
        return new(Blend,Math.Clamp(Material.AlphaCutoff,0f,1f),Material.DoubleSided,Toon);
    }
    private static float Number(JsonElement Value,string Name,float Default)=>
        Value.ValueKind==JsonValueKind.Object&&Value.TryGetProperty(Name,out var Found)&&Found.ValueKind==JsonValueKind.Number?Found.GetSingle():Default;
    private static Vector3 Color(JsonElement Value,string Name,Vector3 Default){
        if(Value.ValueKind!=JsonValueKind.Object||!Value.TryGetProperty(Name,out var Found)||Found.ValueKind!=JsonValueKind.Array||Found.GetArrayLength()<3){ return Default; }
        return new(Found[0].GetSingle(),Found[1].GetSingle(),Found[2].GetSingle());
    }
    private static Vector3 Linear(Vector3 Value){
        static float One(float Channel)=>Channel<=0.04045f?Channel/12.92f:MathF.Pow((Channel+0.055f)/1.055f,2.4f);
        return new(One(Value.X),One(Value.Y),One(Value.Z));
    }
}
