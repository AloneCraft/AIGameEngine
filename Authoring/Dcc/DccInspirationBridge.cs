using System.Numerics;

namespace AIGameEngine.Authoring.Dcc;

public sealed record DccExtractedPaletteColor(string Role,string Hex,byte R,byte G,byte B,double Ratio);

public sealed record DccInspirationExtractionResult(
    string SourceName,
    IReadOnlyList<DccExtractedPaletteColor> Palette,
    double AverageSaturation,
    double AverageLuminance,
    DccStyleGuide GeneratedStyleGuide,
    DccMaterialRecipe SuggestedMaterial,
    DccPixelPalette SuggestedPixelPalette,
    string SuggestedBgmMood,
    int SuggestedBgmBpm,
    string Summary);

/// <summary>
/// #6 コンセプト画像・写真（RGBA8 ピクセル）から代表カラーパレット・彩度／輝度レンジを自動抽出し、
/// 世界観チェッカーのガイド（<see cref="DccStyleGuide"/>）・材質レイヤー・ドット絵パレット・BGM ムードを一貫提案する。
/// </summary>
public static class DccInspirationExtractor{
    public static DccInspirationExtractionResult ExtractFromRgba8(string SourceName,ReadOnlySpan<byte> Rgba8,int Width,int Height){
        if(Width<=0||Height<=0||Rgba8.Length<Width*Height*4){
            throw new ArgumentException("Invalid RGBA8 image buffer.");
        }
        var SafeName=DccAssetBridge.SanitizeFileStem(SourceName,"concept_art");
        var Buckets=new Dictionary<int,(long SumR,long SumG,long SumB,long Count)>();
        double SumSat=0;
        double SumLuma=0;
        double MinSat=1.0;
        double MaxSat=0.0;
        double MinLuma=1.0;
        double MaxLuma=0.0;
        long ValidPixels=0;

        var Stride=Math.Max(1,(Width*Height)/4096);
        for(var Px=0;Px<Width*Height;Px+=Stride){
            var Off=Px*4;
            var A=Rgba8[Off+3];
            if(A<16){continue;}
            var R=Rgba8[Off];
            var G=Rgba8[Off+1];
            var B=Rgba8[Off+2];

            // 4bit 量子化バケットで代表色クラスタを高速・決定論抽出
            var Key=((R>>4)<<8)|((G>>4)<<4)|(B>>4);
            if(Buckets.TryGetValue(Key,out var Acc)){
                Buckets[Key]=(Acc.SumR+R,Acc.SumG+G,Acc.SumB+B,Acc.Count+1);
            }else{
                Buckets[Key]=(R,G,B,1);
            }

            var Rf=R/255.0;
            var Gf=G/255.0;
            var Bf=B/255.0;
            var MaxC=Math.Max(Rf,Math.Max(Gf,Bf));
            var MinC=Math.Min(Rf,Math.Min(Gf,Bf));
            var Sat=MaxC<=1e-6?0.0:(MaxC-MinC)/MaxC;
            var Luma=0.2126*Rf+0.7152*Gf+0.0722*Bf;
            SumSat+=Sat;
            SumLuma+=Luma;
            if(Sat<MinSat){MinSat=Sat;}
            if(Sat>MaxSat){MaxSat=Sat;}
            if(Luma<MinLuma){MinLuma=Luma;}
            if(Luma>MaxLuma){MaxLuma=Luma;}
            ValidPixels++;
        }

        if(ValidPixels==0){
            ValidPixels=1;
            Buckets[0x557]=(85,85,119,1);
        }

        var TopClusters=Buckets.Values
            .OrderByDescending(static V=>V.Count)
            .Take(5)
            .Select(V=>(
                R:(byte)Math.Clamp(V.SumR/V.Count,0,255),
                G:(byte)Math.Clamp(V.SumG/V.Count,0,255),
                B:(byte)Math.Clamp(V.SumB/V.Count,0,255),
                Ratio:(double)V.Count/ValidPixels))
            .ToList();
        while(TopClusters.Count<5){
            var Last=TopClusters[^1];
            TopClusters.Add((Last.R,Last.G,Last.B,0.05));
        }

        string[] Roles=["Primary","Secondary","Accent","Shadow","Highlight"];
        var Palette=new List<DccExtractedPaletteColor>(5);
        for(var I=0;I<5;I++){
            var C=TopClusters[I];
            Palette.Add(new DccExtractedPaletteColor(Roles[I],$"#{C.R:X2}{C.G:X2}{C.B:X2}",C.R,C.G,C.B,Math.Round(C.Ratio,3)));
        }

        var AvgSat=Math.Clamp(SumSat/ValidPixels,0.0,1.0);
        var AvgLuma=Math.Clamp(SumLuma/ValidPixels,0.0,1.0);
        var Guide=new DccStyleGuide(
            $"{SafeName}_Guide",
            MinSaturation:Math.Round(Math.Max(0.02,AvgSat-0.25),3),
            MaxSaturation:Math.Round(Math.Min(0.95,AvgSat+0.28),3),
            MinLuminance:Math.Round(Math.Max(0.04,AvgLuma-0.28),3),
            MaxLuminance:Math.Round(Math.Min(0.96,AvgLuma+0.30),3),
            MinOutlineWidthMm:AvgLuma<0.35?0.5:1.2,
            MaxOutlineWidthMm:AvgLuma<0.35?2.5:4.0,
            MaxDetailDensityPerMeter:28.0,
            MinLoudnessLufs:-24.0,
            MaxLoudnessLufs:-12.0,
            MinReverbWet:AvgLuma<0.35?0.20:0.08,
            MaxReverbWet:0.55);

        var P0=Palette[0];
        var P1=Palette[1];
        var P2=Palette[2];
        var Material=new DccMaterialRecipe{
            Name=$"{SafeName}_mat",
            PhysicsMaterialTag=AvgSat<0.35?"Stone":"Wood",
            AudioMaterialTag=AvgSat<0.35?"Stone":"Wood",
            ToonSteps=AvgSat>0.45?3:4,
            Layers=[
                new DccMaterialLayer("BaseColor",new Vector3(P0.R/255f,P0.G/255f,P0.B/255f),0.68f,0.05f,Vector3.Zero,DccMaskSource.Uniform,1.0f),
                new DccMaterialLayer("EnvironmentTint",new Vector3(P1.R/255f,P1.G/255f,P1.B/255f),0.78f,0.0f,Vector3.Zero,DccMaskSource.UpNormal,0.45f),
                new DccMaterialLayer("AccentGlow",new Vector3(P2.R/255f,P2.G/255f,P2.B/255f),0.35f,0.15f,new Vector3(P2.R/255f,P2.G/255f,P2.B/255f)*0.35f,DccMaskSource.Curvature,0.25f)
            ]
        };

        var PixelPalette=new DccPixelPalette{
            Colors=[
                new DccRgba8(0,0,0,0),
                new DccRgba8(24,20,34,255),
                new DccRgba8(P0.R,P0.G,P0.B,255),
                new DccRgba8(P1.R,P1.G,P1.B,255),
                new DccRgba8(P2.R,P2.G,P2.B,255)
            ]
        };

        var (Mood,Bpm)=AvgLuma<0.32
            ?("dark",96)
            :AvgSat>0.55
                ?("bright",128)
                :("epic",114);

        var Summary=$"画像抽出完了 ({SafeName}): 代表5色 {string.Join(" ",Palette.Select(static P=>P.Hex))} / 平均彩度 {AvgSat:0.00} / 平均輝度 {AvgLuma:0.00} → 推奨BGM {Mood} ({Bpm} BPM)";
        return new DccInspirationExtractionResult(
            SafeName,
            Palette,
            Math.Round(AvgSat,3),
            Math.Round(AvgLuma,3),
            Guide,
            Material,
            PixelPalette,
            Mood,
            Bpm,
            Summary);
    }

    public static (byte[] Rgba8,int Width,int Height) CreateSampleArtworkRgba8(string Theme="FantasyForest"){
        const int W=48;
        const int H=32;
        var Buf=new byte[W*H*4];
        var (Top,Mid,Bot,Accent)=Theme switch{
            "CyberNeon"=>(new DccRgba8(18,14,44,255),new DccRgba8(48,22,92,255),new DccRgba8(16,24,42,255),new DccRgba8(0,228,255,255)),
            "WarmDesert"=>(new DccRgba8(232,164,96,255),new DccRgba8(198,124,68,255),new DccRgba8(146,84,48,255),new DccRgba8(255,222,142,255)),
            "MoonlitRuins"=>(new DccRgba8(22,30,58,255),new DccRgba8(46,62,92,255),new DccRgba8(32,38,52,255),new DccRgba8(168,204,242,255)),
            _=> (new DccRgba8(92,164,218,255),new DccRgba8(64,136,86,255),new DccRgba8(48,92,58,255),new DccRgba8(236,204,112,255))
        };
        for(var Y=0;Y<H;Y++){
            for(var X=0;X<W;X++){
                var Dx=X-W*0.72f;
                var Dy=Y-H*0.28f;
                var Dist=MathF.Sqrt(Dx*Dx+Dy*Dy);
                var Color=Dist<5.5f?Accent:Y<H/3?Top:Y<H*2/3?Mid:Bot;
                var Off=(Y*W+X)*4;
                Buf[Off]=Color.R;
                Buf[Off+1]=Color.G;
                Buf[Off+2]=Color.B;
                Buf[Off+3]=255;
            }
        }
        return (Buf,W,H);
    }
}
