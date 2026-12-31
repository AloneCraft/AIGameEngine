using System.Text.Json;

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
    public required string Name{get;set;}
    public DccTextureKind Kind{get;set;}=DccTextureKind.StoneBrick;
    public int Resolution{get;set;}=64;
    public float NormalStrength{get;set;}=2.4f;
    public float BaseRoughness{get;set;}=0.65f;
    public string PrimaryHex{get;set;}="#6B6E78";
    public string SecondaryHex{get;set;}="#3B3D47";
    public int SliceLeft{get;set;}=12;
    public int SliceRight{get;set;}=12;
    public int SliceTop{get;set;}=12;
    public int SliceBottom{get;set;}=12;

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccTextureStudioRecipe);

    public static DccTextureStudioRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        return JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccTextureStudioRecipe)
            ??throw new InvalidOperationException("テクスチャスタジオレシピの読み込みに失敗しました。");
    }

    public static DccTextureStudioRecipe CreatePreset(string Preset,string? Name=null){
        var Key=(Preset??"").Trim().ToLowerInvariant();
        return Key switch{
            "wood" or "plank" or "woodplank" or "木目"=>new DccTextureStudioRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"WoodPlankTile":Name,
                Kind=DccTextureKind.WoodPlank,Resolution=64,NormalStrength=2.0f,BaseRoughness=0.58f,
                PrimaryHex="#8C6239",SecondaryHex="#4E341D"
            },
            "grass" or "grasstile" or "草原"=>new DccTextureStudioRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"GrassMeadowTile":Name,
                Kind=DccTextureKind.GrassTile,Resolution=64,NormalStrength=1.8f,BaseRoughness=0.82f,
                PrimaryHex="#4C8A3F",SecondaryHex="#2B5926"
            },
            "nineslice" or "9slice" or "uiframe" or "ui枠"=>new DccTextureStudioRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"OrnateUiFrame":Name,
                Kind=DccTextureKind.OrnateUiNineSlice,Resolution=64,NormalStrength=1.5f,BaseRoughness=0.35f,
                PrimaryHex="#9A6CFF",SecondaryHex="#1B1726",
                SliceLeft=14,SliceRight=14,SliceTop=14,SliceBottom=14
            },
            _=>new DccTextureStudioRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"StoneBrickTile":Name,
                Kind=DccTextureKind.StoneBrick,Resolution=64,NormalStrength=2.6f,BaseRoughness=0.72f,
                PrimaryHex="#727684",SecondaryHex="#393C46"
            }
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
        var Size=Math.Clamp(Recipe.Resolution,32,256);
        var Albedo=new byte[Size*Size*4];
        var HeightMap=new float[Size*Size];
        var Roughness=new byte[Size*Size*4];
        var (Pr,Pg,Pb)=DccAiCommandService.ParseHexColor(Recipe.PrimaryHex);
        var (Sr,Sg,Sb)=DccAiCommandService.ParseHexColor(Recipe.SecondaryHex);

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
                        var EdgeDist=Math.Min(Math.Min(X,Size-1-X),Math.Min(Y,Size-1-Y));
                        var IsOuterBorder=EdgeDist<3;
                        var IsGoldTrim=EdgeDist is >=3 and <6;
                        var IsCorner=(X<Recipe.SliceLeft||X>=Size-Recipe.SliceRight)&&(Y<Recipe.SliceTop||Y>=Size-Recipe.SliceBottom);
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
                Roughness[Off]=Rb;Roughness[Off+1]=Rb;Roughness[Off+2]=Rb;Roughness[Off+3]=255;
            }
        }

        // Sobel 微分によるタンジェント空間法線マップ（シームレス wrap サンプリング）
        var Normal=new byte[Size*Size*4];
        var Strength=Math.Clamp(Recipe.NormalStrength,0.2f,8f);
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
                var Ny=-Dy*Strength;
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
        var IsSeamless=Recipe.Kind==DccTextureKind.OrnateUiNineSlice||SeamError<0.12f;
        var Summary=$"テクスチャ「{Recipe.Name}」({Recipe.Kind} {Size}×{Size}) · 法線＋ラフネス生成完了 / シーム誤差 {SeamError:0.000} ({(IsSeamless?"シームレスOK":"境界確認要")})";
        return new DccGeneratedTextureSet(Size,Size,Albedo,Normal,Roughness,SeamError,IsSeamless,Summary);
    }
}
