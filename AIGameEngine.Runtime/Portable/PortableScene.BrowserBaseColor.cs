#if CGE_PLATFORM_BROWSER
using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using AIGameEngine.Contracts;
using AIGameEngine.Engine.Rendering;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Windows;

namespace AIGameEngine.Runtime.Portable;

internal sealed partial class PortableScene {
    private readonly Dictionary<int,byte[]> BaseColorUvs=[];
    private readonly Dictionary<Hash256,int> BaseColorTextureIds=[];
    private readonly List<RenderTextureResource> BaseColorTextures=[];

    private int RegisterBaseColor(int MeshId,in StageMeshCreateInfo Mesh,RenderTextureResource Texture){
        if(Texture.Width==1&&Texture.Height==1&&Texture.Pixels.SequenceEqual(RenderMaterialDefaults.White.Pixels)){return 0;}
        if(!this.BaseColorUvs.ContainsKey(MeshId)){
            var Uvs=new Vector2[Mesh.Indices.Count];
            for(int I=0;I<Uvs.Length;I++){Uvs[I]=Mesh.Uvs[(int)Mesh.Indices[I]];}
            this.BaseColorUvs.Add(MeshId,MemoryMarshal.AsBytes(Uvs.AsSpan()).ToArray());
        }
        if(!this.BaseColorTextureIds.TryGetValue(Texture.ContentHash,out var Id)){
            this.BaseColorTextures.Add(Texture);
            Id=this.BaseColorTextures.Count;
            this.BaseColorTextureIds.Add(Texture.ContentHash,Id);
        }
        return Id;
    }

    internal byte[] MeshBaseColorUvs(int MeshId)=>this.BaseColorUvs.GetValueOrDefault(MeshId)??[];

    internal byte[] BaseColorTextureBytes(int Id,int MaximumDimension){
        if(Id<1||Id>this.BaseColorTextures.Count||MaximumDimension<1){return [];}
        var Texture=this.BaseColorTextures[Id-1];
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
