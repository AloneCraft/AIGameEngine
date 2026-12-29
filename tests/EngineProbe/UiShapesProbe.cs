using System.Globalization;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// 切り抜きの見た目を、tests/UiMenuProbe で「上書き保存」を選んだ所で止めた絵から調べる。
/// 色は、見た目ファイルに書いた色。説明の行は、右下にそろえた黒い箱になる。
/// </summary>
internal static class UiShapesProbe{
    private static readonly (int,int,int) Cyan=(0x27,0xD3,0xE8),Red=(0xE6,0x00,0x12),Black=(0x0A,0x0A,0x0A),White=(0xF5,0xF5,0xF5),Gray=(0x80,0x80,0x80);
    private static readonly Dictionary<string,string> Chosen=new(){["UI_PROBE"]="open",["UI_SHAPES"]="切り抜き",["UI_SHAPES_AT"]="ファイル|上書き保存"};

    internal static JsonObject Windows(){
        var First=UiGameRun.Start(Chosen);
        var Second=UiGameRun.Start(Chosen);
        // 赤い三角の辺が、白い背景に直に接する所。
        var Edges=UiGameRun.Start(new Dictionary<string,string>(Chosen){["UI_SHAPES_AT"]="|設定"});
        var Before=UiGameRun.Start(new Dictionary<string,string>{["UI_PROBE"]="never"});
        var Image=First.Image;
        var Words=First.Words("SHAPES ");
        return new(){
            ["changedPixelsBetweenRuns"]=UiGameRun.Changed(Image,Second.Image),
            ["selectionReached"]=Words[1]=="ファイル|上書き保存"?1:0,
            ["batches"]=int.Parse(Words[5],CultureInfo.InvariantCulture),
            ["problems"]=int.Parse(Words[7],CultureInfo.InvariantCulture),
            // 水色は、行の広さ（約 460×92）の半分ほど。赤はその奥にあるので、はみ出した角だけが見える。
            ["trianglesSeen"]=UiGameRun.CountOf(Image,Cyan)>5000&&UiGameRun.CountOf(Edges.Image,Red)>500?1:0,
            ["letterColorsSeen"]=UiGameRun.CountOf(Image,White)>5000&&UiGameRun.CountOf(Image,Gray)>3000&&UiGameRun.CountOf(Image,Black)>10000?1:0,
            ["helpLineAtCorner"]=UiGameRun.Near(Image.At(1919,1079),Black)&&UiGameRun.Near(Image.At(1919,1030),Black)&&Image.At(1919,1000)==Before.Image.At(1919,1000)?1:0,
            ["jaggedEdges"]=Jagged(Edges.Image)
        };
    }

    /// <summary>
    /// 赤い三角と、その外の白い背景の境で、中間の色を 1 つも通らずに切り替わる所の割合（%）。斜めの辺は、ほとんどの行で 1 画素の中間の色を通る。
    /// </summary>
    private static int Jagged(PngImage Image){
        var (Sharp,Total)=(0,0);
        for(var Y=1;Y<Image.Height-1;Y++){
            for(var X=2;X<Image.Width-2;X++){
                if(!UiGameRun.Near(Image.At(X,Y),Red)){continue;}
                foreach(var Side in new[]{-1,1}){
                    if(UiGameRun.Near(Image.At(X+Side,Y),(255,255,255))){Sharp++;Total++;}
                    else if(UiGameRun.Near(Image.At(X+Side*2,Y),(255,255,255))){Total++;}
                }
            }
        }
        // 辺が見つからなければ、全部がぎざぎざだったことにする。
        if(Total<10){return 100;}
        return Sharp*100/Total;
    }

    internal static JsonObject Cost(){
        var Words=UiGameRun.Start(new Dictionary<string,string>(Chosen){["UI_SHAPES_COST"]="1"}).Words("SHAPES cost ");
        return new(){
            ["cutLookMilliseconds"]=double.Parse(Words[2],CultureInfo.InvariantCulture),
            ["cutLookVertices"]=int.Parse(Words[3],CultureInfo.InvariantCulture),
            ["hundredRowsMilliseconds"]=double.Parse(Words[4],CultureInfo.InvariantCulture),
            ["hundredRowsVertices"]=int.Parse(Words[5],CultureInfo.InvariantCulture)
        };
    }
}
