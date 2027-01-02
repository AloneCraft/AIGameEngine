using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>絵によく出てくる色。</summary>
/// <param name="Ratio">絵の中で、この色に近い画素の割合。</param>
public sealed record DccStyleColor(string Role,string Hex,double Ratio);

/// <summary>ゲームの世界観の基準。絵から取り出した色の一覧と、色・音の範囲。</summary>
public sealed class DccStyleRecipe{
    public const string Folder="Assets/Styles";
    public const string Suffix=".style.json";

    public required string Name{get;set;}
    /// <summary>取り出した元の絵のファイル名。絵から作っていなければ空。</summary>
    public string SourceImage{get;set;}="";
    public double AverageSaturation{get;set;}
    public double AverageLuminance{get;set;}
    public List<DccStyleColor> Palette{get;set;}=[];
    public required DccStyleGuide Guide{get;set;}
    public string SuggestedBgmMood{get;set;}="";
    public int SuggestedBgmBpm{get;set;}

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccStyleRecipe);

    public static DccStyleRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        var Recipe=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccStyleRecipe);
        if(Recipe?.Guide==null||Recipe.Palette==null){throw new InvalidDataException(T("世界観の基準のデータではありません。","This is not world style guide data.","No son datos de guía de estilo del mundo.","不是世界观基准数据。","세계관 기준 데이터가 아닙니다."));}
        Recipe.Guide.Validate();
        return Recipe;
    }
}

/// <summary>
/// 絵から、よく出てくる色と、鮮やかさ・明るさの範囲を取り出す。そこから、世界観の基準と材質の案を作る。
/// </summary>
public static class DccInspirationExtractor{
    private const int Most=5;
    private const int Near=44;
    private static string[] Roles=>[T("いちばん多い色","Most used color","Color más usado","最多的颜色","가장 많은 색"),T("2 番目の色","2nd color","2.º color","第 2 种颜色","두 번째 색"),T("3 番目の色","3rd color","3.er color","第 3 种颜色","세 번째 색"),T("4 番目の色","4th color","4.º color","第 4 种颜色","네 번째 색"),T("5 番目の色","5th color","5.º color","第 5 种颜色","다섯 번째 색")];

    public static DccStyleRecipe Extract(string Name,string SourceImage,DccPicture Picture){
        ArgumentNullException.ThrowIfNull(Picture);
        if(Picture.Tone() is not {} Tone){throw new InvalidOperationException(T("この絵は全部が透明なので、色を取り出せません。","This picture is fully transparent, so no colors can be extracted.","Esta imagen es totalmente transparente, así que no se pueden extraer colores.","这张图片完全透明，无法提取颜色。","이 그림은 전체가 투명해 색을 뽑을 수 없습니다."));}
        var Groups=new Dictionary<int,(long R,long G,long B,int Count)>();
        var Total=0;
        foreach(var Pixel in Picture.Samples()){
            var Key=(Pixel.R>>4)<<8|(Pixel.G>>4)<<4|Pixel.B>>4;
            var Group=Groups.GetValueOrDefault(Key);
            Groups[Key]=(Group.R+Pixel.R,Group.G+Pixel.G,Group.B+Pixel.B,Group.Count+1);
            Total++;
        }
        // 空の濃淡のような、ほとんど同じ色だけで一覧が埋まらないように、近い色は 1 つにまとめる
        var Found=new List<(DccRgba8 Color,int Count)>();
        foreach(var (_,Group) in Groups.OrderByDescending(static Entry=>Entry.Value.Count).ThenBy(static Entry=>Entry.Key)){
            var Color=new DccRgba8((byte)(Group.R/Group.Count),(byte)(Group.G/Group.Count),(byte)(Group.B/Group.Count),255);
            var Same=Found.FindIndex(Entry=>IsNear(Entry.Color,Color));
            if(Same>=0){Found[Same]=(Found[Same].Color,Found[Same].Count+Group.Count);}
            else{Found.Add((Color,Group.Count));}
        }
        var Palette=Found.OrderByDescending(static Entry=>Entry.Count).Take(Most).Select((Entry,Index)=>new DccStyleColor(Roles[Index],DccColor.ToHex(Entry.Color),Math.Round(Entry.Count/(double)Total,3))).ToList();
        var (Saturation,Luminance)=(Tone.Saturation,Tone.Luminance);
        var (Mood,Bpm)=("epic",114);
        if(Luminance<0.32){(Mood,Bpm)=("dark",96);}
        else if(Saturation>0.55){(Mood,Bpm)=("bright",128);}
        return new(){
            Name=Name,
            SourceImage=SourceImage,
            AverageSaturation=Math.Round(Saturation,3),
            AverageLuminance=Math.Round(Luminance,3),
            Palette=Palette,
            // 輪郭線と音の範囲は絵から分からないので、よくある範囲のままにする
            Guide=DccStyleGuide.Common with{
                Name=Name,
                MinSaturation=Math.Round(Math.Max(0.0,Saturation-0.25),3),
                MaxSaturation=Math.Round(Math.Min(1.0,Saturation+0.28),3),
                MinLuminance=Math.Round(Math.Max(0.0,Luminance-0.28),3),
                MaxLuminance=Math.Round(Math.Min(1.0,Luminance+0.30),3),
            },
            SuggestedBgmMood=Mood,
            SuggestedBgmBpm=Bpm,
        };
    }

    private static bool IsNear(DccRgba8 One,DccRgba8 Other){
        var (R,G,B)=(One.R-Other.R,One.G-Other.G,One.B-Other.B);
        return R*R+G*G+B*B<Near*Near;
    }

    /// <summary>取り出した色を重ねた材質の案。1 番目を全体に、2 番目を上向きの面に、3 番目を角に使う。</summary>
    public static DccMaterialRecipe SuggestMaterial(DccStyleRecipe Style){
        ArgumentNullException.ThrowIfNull(Style);
        if(Style.Palette.Count==0){throw new InvalidOperationException(T("色の一覧が空なので、材質を作れません。先に絵から色を取り出してください。","The color list is empty, so no material can be created. Extract colors from a picture first.","La lista de colores está vacía, así que no se puede crear el material. Extrae primero colores de una imagen.","颜色列表为空，无法创建材质。请先从图片中提取颜色。","색 목록이 비어 있어 머티리얼을 만들 수 없습니다. 먼저 그림에서 색을 뽑으세요."));}
        var Colors=Style.Palette.Select(static Entry=>DccColor.ToLinear(DccColor.Parse(Entry.Hex))).ToArray();
        var Recipe=new DccMaterialRecipe{Name=Style.Name,Layers=[new(T("全体","Whole","Todo","整体","전체"),Colors[0],0.68f,0f,default,DccMaskSource.Uniform,1f)]};
        if(Colors.Length>1){Recipe.Layers.Add(new(T("上向きの面","Upward faces","Caras hacia arriba","朝上的面","위를 향한 면"),Colors[1],0.78f,0f,default,DccMaskSource.UpNormal,0.45f));}
        if(Colors.Length>2){Recipe.Layers.Add(new(T("角","Edges","Aristas","棱角","모서리"),Colors[2],0.5f,0f,default,DccMaskSource.Curvature,0.25f));}
        return Recipe;
    }
}
