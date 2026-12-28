using System.Text.Json.Nodes;
using AIGameEngine.UnrealImport;
using AIGameEngine.UnrealImport.Surfaces;
namespace UnrealImportTests;
/// <summary>UE の部品の設定を、エンジンの部品の値へ直す所。</summary>
public sealed class Convert:IDisposable{
    private readonly string Folder=Directory.CreateTempSubdirectory("部品の試験").FullName;
    public void Dispose()=>Directory.Delete(this.Folder,true);
    private Source Project(bool Extended){
        var Config=Path.Combine(this.Folder,Extended.ToString(),"Config");
        Directory.CreateDirectory(Config);
        File.WriteAllText(Path.Combine(Config,"DefaultEngine.ini"),$"[/Script/Engine.RendererSettings]\nr.DefaultFeature.AutoExposure.ExtendDefaultLuminanceRange={Extended}\n");
        return new(Path.GetDirectoryName(Config)!,this.Folder,"見本");
    }
    private static double Number(JsonObject Made,string Name)=>double.Parse(Made[Name]!.ToJsonString(),System.Globalization.CultureInfo.InvariantCulture);
    private static JsonObject Made(string Text,Source Source,Materials? Materials=null)=>AIGameEngine.UnrealImport.Convert.PostValues(UnrealText.Struct(Text),Source,Materials);
    [Fact,Trait("Category","Unit")]public void PostValues(){
        {
            //「変える」と書いた値だけを使う
            var Values=Made("(bOverride_BloomIntensity=True,BloomIntensity=2,VignetteIntensity=0.9)",this.Project(true));
            Assert.Equal(2,Number(Values,"BloomIntensity"),5);
            Assert.False(Values.ContainsKey("VignetteIntensity"));
        }
        {
            //写真の単位で書くプロジェクトでは、露出の範囲をそのまま使う
            var Values=Made("(bOverride_AutoExposureMinBrightness=True,AutoExposureMinBrightness=3)",this.Project(true));
            Assert.Equal(3,Number(Values,"MinEv100"),5);
        }
        {
            //輝度で書くプロジェクトでは、log2(輝度/1.2) にする
            var Values=Made("(bOverride_AutoExposureMinBrightness=True,AutoExposureMinBrightness=2.4)",this.Project(false));
            Assert.Equal(1,Number(Values,"MinEv100"),5);
        }
        {
            //にじみの 1 枚だけを変えても、残りの 5 枚は UE の既定のまま
            var Layers=Made("(bOverride_Bloom2Size=True,Bloom2Size=5)",this.Project(true))["BloomLayers"]!.GetValue<string>().Split('|');
            Assert.Equal(6,Layers.Length);
            Assert.Equal("5,0.138,0.138,0.138",Layers[1]);
            Assert.Equal("0.3,0.3465,0.3465,0.3465",Layers[0]);
        }
    }
    [Fact,Trait("Category","Unit")]public void PostProcess(){
        {
            //画面全体の材質は、重みのある物だけを、書いた順に並べる。下の範囲の材質は、その範囲が掛けるので写さない
            var Source=this.Project(true);
            foreach(var Name in (string[])["A","B","C","D"]){
                var Path_=Path.Combine(Source.From,"Game",Name+".t3d");
                Directory.CreateDirectory(Path.GetDirectoryName(Path_)!);
                File.WriteAllText(Path_,$"Begin Object Class=/Script/Engine.Material Name=\"{Name}\"\n   MaterialDomain=MD_PostProcess\n   BlendableLocation=BL_SceneColorAfterDOF\nEnd Object\n");
            }
            static string Row(string Name,string Weight)=>$"(Weight={Weight},Object=\"/Script/Engine.Material'/Game/{Name}.{Name}'\")";
            var Below=$"(WeightedBlendables=(Array=({Row("D","1.0")})))";
            var Mine=$"(WeightedBlendables=(Array=({Row("B","1.0")},{Row("C","0.0")},{Row("A","1.0")})))";
            var Values=AIGameEngine.UnrealImport.Convert.PostProcess([Below,Mine],true,0,0,[1,1,1],Source,new Materials(Source));
            var Names=Values["Materials"]!.GetValue<string>().Split('|');
            Assert.Equal(2,Names.Length);
            Assert.Contains("/Game/B",Names[0]);
            Assert.Contains("/Game/A",Names[1]);
            Assert.False(AIGameEngine.UnrealImport.Convert.PostProcess([Below,"()"],true,0,0,[1,1,1],Source,new Materials(Source)).ContainsKey("Materials"));
        }
    }
}
