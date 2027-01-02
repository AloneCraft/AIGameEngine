using System.Text.Json;
using System.Text.Json.Serialization;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public enum DccTextureKind{
    StoneBrick,
    WoodPlank,
    GrassTile,
    OrnateUiNineSlice
}

/// <summary>
/// シームレス背景テクスチャ・法線マップ・ラフネス・9-Slice UI 枠のレシピ。
/// </summary>
public sealed class DccTextureStudioRecipe{
    public const string Folder="Assets/Textures";
    public const string Suffix=".texstudio.json";
    public const int MinResolution=32;
    public const int MaxResolution=1024;

    public required string Name{get;set;}
    public DccTextureKind Kind{get;set;}=DccTextureKind.StoneBrick;
    public int Resolution{get;set;}=64;
    public float NormalStrength{get;set;}=2.4f;
    public float BaseRoughness{get;set;}=0.65f;
    public string PrimaryHex{get;set;}="#6B6E78";
    public string SecondaryHex{get;set;}="#3B3D47";
    /// <summary>9 分割の枠で、伸ばさずに残す四隅の幅。64 画素の絵のときの画素数で表す。</summary>
    [JsonPropertyName("sliceLeft")]public int Slice{get;set;}=12;

    /// <summary>実際の大きさの絵で、伸ばさずに残す四隅の幅（画素）。</summary>
    public int SliceFor(int Size)=>Math.Clamp((int)MathF.Round(this.Slice*Size/64f),1,Size/2-1);

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccTextureStudioRecipe);

    public static DccTextureStudioRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        return JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccTextureStudioRecipe)
            ??throw new InvalidDataException(T("画像の編集データではありません。","This is not image edit data.","No son datos de edición de imágenes.","这不是图像编辑数据。","이미지 편집 데이터가 아닙니다."));
    }

    public static DccTextureStudioRecipe CreatePreset(string Preset,string? Name=null){
        var Key=(Preset??"").Trim().ToLowerInvariant();
        return Key switch{
            "wood" or "plank" or "woodplank" or "木目" or "madera" or "木纹" or "나뭇결"=>new DccTextureStudioRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"WoodPlankTile":Name,
                Kind=DccTextureKind.WoodPlank,Resolution=64,NormalStrength=2.0f,BaseRoughness=0.58f,
                PrimaryHex="#8C6239",SecondaryHex="#4E341D"
            },
            "grass" or "grasstile" or "草原" or "pradera" or "hierba" or "草地" or "초원"=>new DccTextureStudioRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"GrassMeadowTile":Name,
                Kind=DccTextureKind.GrassTile,Resolution=64,NormalStrength=1.8f,BaseRoughness=0.82f,
                PrimaryHex="#4C8A3F",SecondaryHex="#2B5926"
            },
            "nineslice" or "9slice" or "uiframe" or "ui枠" or "marco ui" or "ui框" or "ui틀"=>new DccTextureStudioRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"OrnateUiFrame":Name,
                Kind=DccTextureKind.OrnateUiNineSlice,Resolution=64,NormalStrength=1.5f,BaseRoughness=0.35f,
                PrimaryHex="#9A6CFF",SecondaryHex="#1B1726",
                Slice=14
            },
            "" or "stone" or "brick" or "stonebrick" or "石畳" or "adoquín" or "石板路" or "돌길"=>new DccTextureStudioRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"StoneBrickTile":Name,
                Kind=DccTextureKind.StoneBrick,Resolution=64,NormalStrength=2.6f,BaseRoughness=0.72f,
                PrimaryHex="#727684",SecondaryHex="#393C46"
            },
            _=>throw new ArgumentException(T($"画像の見本「{Preset}」はありません。使える見本: stone, wood, grass, nineslice",$"There is no image sample “{Preset}”. Available samples: stone, wood, grass, nineslice",$"No existe la muestra de imagen «{Preset}». Muestras disponibles: stone, wood, grass, nineslice",$"没有图像样本“{Preset}”。可用样本：stone, wood, grass, nineslice",$"이미지 견본 ‘{Preset}’이(가) 없습니다. 사용할 수 있는 견본: stone, wood, grass, nineslice"))
        };
    }
}

public sealed record DccGeneratedTextureSet(
    int Width,
    int Height,
    byte[] AlbedoRgba,
    byte[] NormalRgba,
    byte[] RoughnessRgba,
    float SeamError,
    bool IsSeamless,
    string Summary);

/// <summary>
/// シームレス周期タイリングテクスチャ・タンジェント空間法線マップ・ラフネス・9-Slice UI 枠生成器。
/// </summary>
public static class DccTextureStudioEngine{
    public static DccGeneratedTextureSet Generate(DccTextureStudioRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Size=Recipe.Resolution;
        if(Size is <DccTextureStudioRecipe.MinResolution or >DccTextureStudioRecipe.MaxResolution){
            throw new InvalidOperationException(T($"画像の大きさは {DccTextureStudioRecipe.MinResolution} から {DccTextureStudioRecipe.MaxResolution} までです。",$"Image size must be from {DccTextureStudioRecipe.MinResolution} to {DccTextureStudioRecipe.MaxResolution}.",$"El tamaño de la imagen debe estar entre {DccTextureStudioRecipe.MinResolution} y {DccTextureStudioRecipe.MaxResolution}.",$"图像大小须在 {DccTextureStudioRecipe.MinResolution} 到 {DccTextureStudioRecipe.MaxResolution} 之间。",$"이미지 크기는 {DccTextureStudioRecipe.MinResolution}부터 {DccTextureStudioRecipe.MaxResolution}까지입니다."));
        }
        var Slice=Recipe.SliceFor(Size);
        var Albedo=new byte[Size*Size*4];
        var HeightMap=new float[Size*Size];
        var Roughness=new byte[Size*Size*4];
        var (Pr,Pg,Pb,_)=DccColor.Parse(Recipe.PrimaryHex);
        var (Sr,Sg,Sb,_)=DccColor.Parse(Recipe.SecondaryHex);

        for(var Y=0;Y<Size;Y++){
            var V=Y/(float)Size;
            for(var X=0;X<Size;X++){
                var U=X/(float)Size;
                var Idx=Y*Size+X;
                var Off=Idx*4;
                float H;
                float Blend;
                byte Alpha=255;

                switch(Recipe.Kind){
                    case DccTextureKind.StoneBrick:{
                        var Rows=4;
                        var Cols=2;
                        var RowF=V*Rows;
                        var RowIdx=(int)MathF.Floor(RowF);
                        var LocalV=RowF-RowIdx;
                        var Shift=(RowIdx&1)==1?0.5f:0f;
                        var ColF=(U*Cols+Shift)%Cols;
                        var LocalU=ColF-MathF.Floor(ColF);
                        var Mortar=LocalU<0.07f||LocalU>0.93f||LocalV<0.09f||LocalV>0.91f;
                        var Grain=0.5f+0.5f*MathF.Sin(U*MathF.Tau*4f+MathF.Cos(V*MathF.Tau*4f))*MathF.Cos(V*MathF.Tau*6f);
                        H=Mortar?0.12f:0.62f+Grain*0.32f;
                        Blend=Mortar?0.15f:0.68f+Grain*0.28f;
                        break;
                    }
                    case DccTextureKind.WoodPlank:{
                        var Planks=4;
                        var LocalV=(V*Planks)%1f;
                        var Seam=LocalV<0.06f||LocalV>0.94f;
                        var Ring=0.5f+0.5f*MathF.Sin(U*MathF.Tau*2f+MathF.Sin(V*MathF.Tau*Planks)*1.4f);
                        H=Seam?0.15f:0.55f+Ring*0.35f;
                        Blend=Seam?0.18f:0.52f+Ring*0.42f;
                        break;
                    }
                    case DccTextureKind.GrassTile:{
                        var WaveA=0.5f+0.5f*MathF.Sin(U*MathF.Tau*3f+V*MathF.Tau*2f);
                        var WaveB=0.5f+0.5f*MathF.Cos(U*MathF.Tau*5f-V*MathF.Tau*4f);
                        var Blade=WaveA*0.55f+WaveB*0.45f;
                        H=0.35f+Blade*0.60f;
                        Blend=0.30f+Blade*0.65f;
                        break;
                    }
                    default:{ // OrnateUiNineSlice
                        //枠の太さは、絵の大きさを変えても同じ割合にする
                        var EdgeDist=Math.Min(Math.Min(X,Size-1-X),Math.Min(Y,Size-1-Y))*64/Size;
                        var IsOuterBorder=EdgeDist<3;
                        var IsGoldTrim=EdgeDist is >=3 and <6;
                        var IsCorner=(X<Slice||X>=Size-Slice)&&(Y<Slice||Y>=Size-Slice);
                        if(IsOuterBorder){H=0.95f;Blend=1.0f;Alpha=255;}
                        else if(IsGoldTrim){H=0.78f;Blend=0.82f;Alpha=255;}
                        else if(IsCorner&&EdgeDist<10){H=0.65f;Blend=0.55f;Alpha=240;}
                        else{H=0.20f;Blend=0.08f;Alpha=220;}
                        break;
                    }
                }

                HeightMap[Idx]=Math.Clamp(H,0f,1f);
                var R=(byte)Math.Clamp(Sr+(Pr-Sr)*Blend,0f,255f);
                var G=(byte)Math.Clamp(Sg+(Pg-Sg)*Blend,0f,255f);
                var B=(byte)Math.Clamp(Sb+(Pb-Sb)*Blend,0f,255f);
                Albedo[Off]=R;Albedo[Off+1]=G;Albedo[Off+2]=B;Albedo[Off+3]=Alpha;

                var RoughVal=Math.Clamp(Recipe.BaseRoughness+(1f-H)*0.28f-0.12f,0.08f,0.98f);
                var Rb=(byte)(RoughVal*255f);
                //ゲームは緑を粗さ、青を金属らしさとして読む
                Roughness[Off]=255;Roughness[Off+1]=Rb;Roughness[Off+2]=0;Roughness[Off+3]=255;
            }
        }

        // Sobel 微分によるタンジェント空間法線マップ（シームレス wrap サンプリング）
        var Normal=new byte[Size*Size*4];
        //差の合計は傾きの 8 倍になる。画素の細かさにも比例して小さくなるので、絵の大きさを変えても同じ凹凸に見えるように直す
        var Strength=Math.Clamp(Recipe.NormalStrength,0f,8f)*Size/(64f*8f);
        float SampleH(int X,int Y){
            var Wx=((X%Size)+Size)%Size;
            var Wy=((Y%Size)+Size)%Size;
            return HeightMap[Wy*Size+Wx];
        }
        for(var Y=0;Y<Size;Y++){
            for(var X=0;X<Size;X++){
                var Tl=SampleH(X-1,Y-1);var Tc=SampleH(X,Y-1);var Tr=SampleH(X+1,Y-1);
                var Ml=SampleH(X-1,Y);                         var Mr=SampleH(X+1,Y);
                var Bl=SampleH(X-1,Y+1);var Bc=SampleH(X,Y+1);var Br=SampleH(X+1,Y+1);
                var Dx=(Tr+2f*Mr+Br)-(Tl+2f*Ml+Bl);
                var Dy=(Bl+2f*Bc+Br)-(Tl+2f*Tc+Tr);
                var Nx=-Dx*Strength;
                //ゲームの法線の画像は、緑が絵の上向き。絵の行は下へ進むので、符号は横と逆になる
                var Ny=Dy*Strength;
                var Nz=1.0f;
                var Len=MathF.Sqrt(Nx*Nx+Ny*Ny+Nz*Nz);
                Nx/=Len;Ny/=Len;Nz/=Len;
                var Off=(Y*Size+X)*4;
                Normal[Off]=(byte)Math.Clamp((Nx*0.5f+0.5f)*255f,0f,255f);
                Normal[Off+1]=(byte)Math.Clamp((Ny*0.5f+0.5f)*255f,0f,255f);
                Normal[Off+2]=(byte)Math.Clamp((Nz*0.5f+0.5f)*255f,0f,255f);
                Normal[Off+3]=255;
            }
        }

        // 上下・左右の境界シーム誤差を計測（0 に近いほど完全シームレス）
        var DiffSum=0f;
        var Samples=0;
        for(var I=0;I<Size;I++){
            var L=(I*Size)*4;
            var R=(I*Size+(Size-1))*4;
            DiffSum+=MathF.Abs(Albedo[L]-Albedo[R])+MathF.Abs(Albedo[L+1]-Albedo[R+1])+MathF.Abs(Albedo[L+2]-Albedo[R+2]);
            var T=I*4;
            var B=((Size-1)*Size+I)*4;
            DiffSum+=MathF.Abs(Albedo[T]-Albedo[B])+MathF.Abs(Albedo[T+1]-Albedo[B+1])+MathF.Abs(Albedo[T+2]-Albedo[B+2]);
            Samples+=6;
        }
        var SeamError=DiffSum/(Math.Max(1,Samples)*255f);
        var IsSeamless=SeamError<0.12f;
        var Edges=T("継ぎ目は目立ちません","Seams are not noticeable","Las uniones no se notan","接缝不明显","이음새가 눈에 띄지 않습니다");
        if(!IsSeamless){Edges=T("継ぎ目が見えるかもしれません","Seams may be visible","Puede que se vean las uniones","接缝可能可见","이음새가 보일 수 있습니다");}
        if(Recipe.Kind==DccTextureKind.OrnateUiNineSlice){Edges=T($"四隅 {Slice} 画素は伸ばさない枠",$"Corner frame of {Slice} px not stretched",$"Marco de esquinas de {Slice} px sin estirar",$"四角 {Slice} 像素不拉伸的边框",$"네 모서리 {Slice}픽셀은 늘리지 않는 틀");}
        var Summary=T($"「{Recipe.Name}」{Size}×{Size} · {Edges}（端の色の差 {SeamError:P0}）",$"“{Recipe.Name}” {Size}×{Size} · {Edges} (edge color difference {SeamError:P0})",$"«{Recipe.Name}» {Size}×{Size} · {Edges} (diferencia de color en bordes {SeamError:P0})",$"“{Recipe.Name}”{Size}×{Size} · {Edges}（边缘色差 {SeamError:P0}）",$"‘{Recipe.Name}’ {Size}×{Size} · {Edges}(가장자리 색 차이 {SeamError:P0})");
        return new DccGeneratedTextureSet(Size,Size,Albedo,Normal,Roughness,SeamError,IsSeamless,Summary);
    }
}
