#if CGE_PLATFORM_BROWSER
using System.Runtime.InteropServices;

namespace AIGameEngine.Runtime.Portable;

/// <summary>ボリューム中心を原点にした天空遮蔽アセットを、一度だけ検証して GPU 用の値列にする。</summary>
internal sealed class PortableSurfaceSkyOcclusion {
    private string? LastPath;
    private byte[] Cached=[];
    internal byte[] Packet { get;private set; }=[];
    internal int Revision { get;private set; }

    internal void Select(string? Path){
        if(!string.IsNullOrEmpty(Path)&&!string.Equals(Path,this.LastPath,StringComparison.Ordinal)){
            this.LastPath=Path;
            try{this.Cached=Read(Path);}
            catch(Exception Error) when(Error is IOException or InvalidDataException){
                Console.Error.WriteLine($"天空遮蔽アセットを読み込めませんでした: {Path} ({Error.Message})");
                this.Cached=[];
            }
        }
        byte[] Next;
        if(string.IsNullOrEmpty(Path)){
            Next=Array.Empty<byte>();
        }else{
            Next=this.Cached;
        }
        if(ReferenceEquals(this.Packet,Next)){return;}
        this.Packet=Next;
        this.Revision++;
    }

    private static byte[] Read(string Path){
        if(!Path.StartsWith("Assets/",StringComparison.Ordinal)||!Path.EndsWith(".cgesky",StringComparison.OrdinalIgnoreCase)
            ||Path.Contains('\\')||Path.Split('/').Any(Segment=>Segment is "" or "." or "..")){
            throw new InvalidDataException("Assets/ 以下の .cgesky パスを使用してください。");
        }
        using var Stream=typeof(PortableSurfaceSkyOcclusion).Assembly.GetManifestResourceStream("Cge.SurfaceSky/"+Path)
            ??throw new FileNotFoundException("ベイク済みアセットがゲームに含まれていません。");
        Span<byte> Magic=stackalloc byte[4];
        Stream.ReadExactly(Magic);
        if(!Magic.SequenceEqual("SKY1"u8)||Stream.Length is <20 or >2097172){
            throw new InvalidDataException("未対応の天空遮蔽形式です。");
        }
        var Packet=new byte[checked((int)Stream.Length-4)];
        Stream.ReadExactly(Packet);
        var Values=MemoryMarshal.Cast<byte,float>(Packet);
        float Origin=Values[0],Spacing=Values[1],Width=Values[2],Layers=Values[3];
        if(!float.IsFinite(Origin)||!float.IsFinite(Spacing)||Spacing<=0||Width is <2 or >128||Layers is <1 or >8
            ||(int)Width!=Width||(int)Layers!=Layers||Packet.Length!=(1+(int)(Width*Width*Layers))*16){
            throw new InvalidDataException("天空遮蔽の格子サイズが不正です。");
        }
        for(int Index=4;Index<Values.Length;Index+=4){
            if(!float.IsFinite(Values[Index])||!(Values[Index+1]>=0&&Values[Index+1]<=1)||Values[Index+3] is not (0 or 1)){
                throw new InvalidDataException("天空遮蔽サンプルが不正です。");
            }
        }
        return Packet;
    }
}
#endif
