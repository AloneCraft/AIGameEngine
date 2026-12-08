#if CGE_PLATFORM_BROWSER
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using AIGameEngine.Contracts;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Windows;

namespace AIGameEngine.Runtime.Portable;

/// <summary>
/// WebGPU へ渡す面の素材。メッシュは三角形ごとに展開した頂点で描くので、UV と接線も同じ並びで用意する（位置と法線の頂点バッファは、
/// スキニングと影の経路で同じ形式のまま共有する）。素材は 4 枚の画像の番号と発光の輝度の組で、画像は内容のハッシュで 1 つの番号にまとめる。
/// </summary>
internal sealed partial class PortableScene {
    private readonly Dictionary<int,(byte[] Uvs,byte[] Tangents)> SurfaceVertices=[];
    private readonly Dictionary<Hash256,int> SurfaceTextureIds=[];
    private readonly List<RenderTextureResource> SurfaceTextures=[];
    private readonly Dictionary<(int,int,int,int,Vector3),int> SurfaceIds=[];
    private readonly List<(int BaseColor,int Normal,int MetallicRoughness,int Emissive,Vector3 EmissiveNits)> Surfaces=[];

    /// <summary>メッシュと素材の面を登録し、素材の番号（1 から）を返す。画像も発光もない素材は 0。</summary>
    private int RegisterSurface(int MeshId,in StageMeshCreateInfo Mesh,in StageMaterialCreateInfo Material){
        if(PortableSurface.From(Material) is not { } Surface){return 0;}
        if(!this.SurfaceVertices.ContainsKey(MeshId)){
            var Uvs=new Vector2[Mesh.Indices.Count];
            var Tangents=new Vector4[Mesh.Indices.Count];
            for(int I=0;I<Uvs.Length;I++){
                int Vertex=(int)Mesh.Indices[I];
                Uvs[I]=Mesh.Uvs[Vertex];
                Tangents[I]=PortableSurface.Tangent(Mesh,Vertex);
            }
            this.SurfaceVertices.Add(MeshId,(MemoryMarshal.AsBytes(Uvs.AsSpan()).ToArray(),MemoryMarshal.AsBytes(Tangents.AsSpan()).ToArray()));
        }
        var Key=(this.TextureId(Surface.BaseColor),this.TextureId(Surface.Normal),this.TextureId(Surface.MetallicRoughness),
            this.TextureId(Surface.Emissive),Surface.EmissiveNits);
        if(!this.SurfaceIds.TryGetValue(Key,out var Id)){
            this.Surfaces.Add(Key);
            Id=this.Surfaces.Count;
            this.SurfaceIds.Add(Key,Id);
        }
        return Id;
    }

    private int TextureId(RenderTextureResource Texture){
        if(!this.SurfaceTextureIds.TryGetValue(Texture.ContentHash,out var Id)){
            this.SurfaceTextures.Add(Texture);
            Id=this.SurfaceTextures.Count;
            this.SurfaceTextureIds.Add(Texture.ContentHash,Id);
        }
        return Id;
    }

    internal Vector3 SurfaceEmissiveNits(int Id){
        if(Id<1||Id>this.Surfaces.Count){return Vector3.Zero;}
        return this.Surfaces[Id-1].EmissiveNits;
    }

    internal byte[] MeshSurfaceUvs(int MeshId){
        if(this.SurfaceVertices.TryGetValue(MeshId,out var Vertices)){
            return Vertices.Uvs;
        }else{
            return [];
        }
    }

    internal byte[] MeshSurfaceTangents(int MeshId){
        if(this.SurfaceVertices.TryGetValue(MeshId,out var Vertices)){
            return Vertices.Tangents;
        }else{
            return [];
        }
    }

    /// <summary>素材の 4 枚の画像の番号（基本色、法線、metallic と粗さ、発光）。</summary>
    internal int[] SurfaceTextureIdsOf(int Id){
        if(Id<1||Id>this.Surfaces.Count){return [];}
        var Surface=this.Surfaces[Id-1];
        return [Surface.BaseColor,Surface.Normal,Surface.MetallicRoughness,Surface.Emissive];
    }

    internal byte[] SurfaceTextureBytes(int Id,int MaximumDimension){
        if(Id<1||Id>this.SurfaceTextures.Count||MaximumDimension<1){return [];}
        var Texture=this.SurfaceTextures[Id-1];
        if(Math.Max(Texture.Width,Texture.Height)<=MaximumDimension){
            return TexturePacket(Texture.Width,Texture.Height,Texture.Pixels);
        }
        if(Texture.PreparedMipChain?.Levels.FirstOrDefault(Level=>Math.Max(Level.Width,Level.Height)<=MaximumDimension) is { } Mip){
            return TexturePacket(Mip.Width,Mip.Height,Mip.Pixels);
        }
        // 古い素材のミップがない場合も、アダプターの上限内で元の画像を表示する。
        int Width=Texture.Width,Height=Texture.Height;
        while(Math.Max(Width,Height)>MaximumDimension){Width=Math.Max(1,Width/2);Height=Math.Max(1,Height/2);}
        var Bytes=TexturePacket(Width,Height,[]);
        var Source=Texture.Pixels;
        for(int Y=0;Y<Height;Y++){
            int Row=Y*Texture.Height/Height*Texture.Width;
            for(int X=0;X<Width;X++){
                int Column=X*Texture.Width/Width;
                Source.Slice((Row+Column)*4,4).CopyTo(Bytes.AsSpan(8+(Y*Width+X)*4,4));
            }
        }
        return Bytes;
    }

    private static byte[] TexturePacket(int Width,int Height,ReadOnlySpan<byte> Pixels){
        var Bytes=new byte[checked(8+Width*Height*4)];
        BinaryPrimitives.WriteInt32LittleEndian(Bytes,Width);
        BinaryPrimitives.WriteInt32LittleEndian(Bytes.AsSpan(4),Height);
        Pixels.CopyTo(Bytes.AsSpan(8));
        return Bytes;
    }
}
#endif
