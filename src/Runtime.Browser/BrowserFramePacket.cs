using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AIGameEngine.Rendering;
using AIGameEngine.Runtime.Windows;

namespace AIGameEngine.Runtime.Browser;

/// <summary>
/// Browser レンダラー（JS / WebGPU）へ渡すフレーム先頭パケットの厳密なバイナリ ABI（32 float = 128 byte）。
/// フィールド順は <c>wwwroot</c> 側シェーダー／ローダーと 1 対 1 に対応する。
/// </summary>
[StructLayout(LayoutKind.Sequential,Pack=4)]
internal struct BrowserFrameHeader {
    public float FovYRadians;
    public float NearZ;
    public float FarZ;
    public Vector3 TowardLight;
    public float AutoExposureEnabled;
    public Vector3 Sun;
    public float ShadowBiasMeters;
    public Vector3 WorldUp;
    public Vector3 WorldRight;
    public Vector3 Ambient;
    public Vector3 AtmosphereRadiance;
    public float HasAtmosphereRadiance;
    public float UnrealFilmic;
    public Vector3 LowerAmbient;
    public float OrthographicSize;
    public float PixelWidth;
    public float PixelHeight;
    public float PixelColorLevels;
}

/// <summary>
/// Browser レンダラーへ渡す 1 描画項目あたりの厳密なバイナリ ABI（49 float = 196 byte）。
/// </summary>
[StructLayout(LayoutKind.Sequential,Pack=4)]
internal struct BrowserDrawRecord {
    public float MeshIndex;
    public Matrix4x4 Pose;
    public Vector4 Color;
    public Matrix4x4 GridPose;
    public float GridSizeMeters;
    public float SubGridDivisions;
    public float WireHalfWidth;
    public float GridPadding0;
    public Vector3 GridColor;
    public float GridPadding1;
    public Vector3 SubGridColor;
    public float CastsShadow;
}

internal static class BrowserFramePacket {
    internal static byte[]Encode(PortableFrame Frame){
        var Draws=Frame.Draws.Span;
        var HeaderBytes=Unsafe.SizeOf<BrowserFrameHeader>();
        var RecordBytes=Unsafe.SizeOf<BrowserDrawRecord>();
        var Result=new byte[checked(HeaderBytes+RecordBytes*Draws.Length)];
        var Span=Result.AsSpan();

        var AutoExposureFlag=0f;
        if(Frame.AutoExposure.HasValue){ AutoExposureFlag=1f; }
        var ShadowBias=-1f;
        if(Frame.ShadowBiasMeters is { } Bias){ ShadowBias=Bias; }
        var Atmosphere=Vector3.Zero;
        var HasAtmosphere=0f;
        if(Frame.AtmosphereRadiance is { } Radiance){
            Atmosphere=Radiance;
            HasAtmosphere=1f;
        }
        var FilmicFlag=0f;
        if(Frame.UnrealFilmic){ FilmicFlag=1f; }
        var Pixel=new PixelLookSettings(Frame.Camera.PixelWidth,Frame.Camera.PixelHeight,Frame.Camera.PixelColorLevels);
        var PixelWidth=0f;
        var PixelHeight=0f;
        var PixelLevels=0f;
        if(Pixel.IsEnabled){
            PixelWidth=Pixel.Width;
            PixelHeight=Pixel.Height;
            PixelLevels=Pixel.ColorLevels;
        }

        var Header=new BrowserFrameHeader {
            FovYRadians=Frame.Camera.FovYRadians,
            NearZ=Frame.Camera.NearZ,
            FarZ=Frame.Camera.FarZ,
            TowardLight=Frame.TowardLight,
            AutoExposureEnabled=AutoExposureFlag,
            Sun=Frame.Sun,
            ShadowBiasMeters=ShadowBias,
            WorldUp=Frame.WorldUp,
            WorldRight=Frame.WorldRight,
            Ambient=Frame.Ambient,
            AtmosphereRadiance=Atmosphere,
            HasAtmosphereRadiance=HasAtmosphere,
            UnrealFilmic=FilmicFlag,
            LowerAmbient=Frame.LowerAmbient,
            OrthographicSize=Frame.Camera.PortableOrthographicSize,
            PixelWidth=PixelWidth,
            PixelHeight=PixelHeight,
            PixelColorLevels=PixelLevels,
        };
        MemoryMarshal.Write(Span,in Header);

        var Records=MemoryMarshal.Cast<byte,BrowserDrawRecord>(Span[HeaderBytes..]);
        for(var I=0;I<Draws.Length;I++){
            var Draw=Draws[I];
            var Grid=Draw.Grid;
            var CastsShadow=0f;
            if(Draw.CastsShadow){ CastsShadow=1f; }
            Records[I]=new BrowserDrawRecord {
                MeshIndex=Draw.Mesh,
                Pose=Draw.Pose,
                Color=Draw.Color,
                GridPose=Draw.GridPose,
                GridSizeMeters=Grid.GridSizeMeters,
                SubGridDivisions=Grid.SubGridDivisions,
                WireHalfWidth=Grid.WireHalfWidth,
                GridColor=Grid.GridColor,
                SubGridColor=Grid.SubGridColor,
                CastsShadow=CastsShadow,
            };
        }
        return Result;
    }
}
