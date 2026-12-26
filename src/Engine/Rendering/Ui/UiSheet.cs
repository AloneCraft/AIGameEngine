using System.Numerics;
namespace CSharpGameEngine.Rendering;
/// <summary>絵の一部を書き換える。<c>RenderServer.UpdateTextureRegion</c> と同じ形。</summary>
public delegate void UiSheetSend(RenderTextureResource Texture,int X,int Y,int Width,int Height,ReadOnlySpan<byte>Rgba8);
/// <summary><see cref="UiSheet"/> の中の場所。</summary>
/// <param name="From">左上の UV。</param>
/// <param name="To">右下の UV。</param>
/// <param name="Channel">字の距離が入っている色の成分。絵なら 0。</param>
internal readonly record struct UiSpot(Vector2 From,Vector2 To,int Channel);
/// <summary>
/// 使う字、白い点、小さな絵を集めた 1 枚の絵。字体や絵が替わるたびに描く命令を分けなくて済む。
/// 字の距離は 1 点 1 バイトなので、4 つの色の成分に別々の字を入れる。
/// </summary>
internal sealed class UiSheet {
    internal const int Side=2048;
    /// <summary>これより大きい絵は、別の絵のまま描く。</summary>
    internal const int MostImage=256;
    private sealed class Shelf(int Y,int Height,bool IsImage) {
        internal int Y { get; }=Y;
        internal int Height { get; }=Height;
        internal bool IsImage { get; }=IsImage;
        internal readonly int[]Used=new int[4];
    }
    private readonly List<Shelf>Shelves=[];
    private readonly Dictionary<(FontAtlas Font,int CodePoint),UiSpot>Glyphs=[];
    private readonly Dictionary<RenderTextureResource,UiSpot>Images=[];
    private int Bottom;
    /// <summary>まだ描画器へ送っていない範囲。</summary>
    private (int Left,int Top,int Right,int Bottom)Changed;
    internal UiSheet()=>this.Reset();
    internal RenderTextureResource Texture { get; }=RenderTextureResource.CreateDynamic(Side,Side,RenderTextureColorSpace.Linear);
    /// <summary>全部白い点。</summary>
    internal Vector2 White { get;private set; }
    /// <summary>空にするたびに増える。違っていれば、前に聞いた場所は使えない。</summary>
    internal int Version { get;private set; }
    /// <summary>空にする。前の中身を指す頂点は使えなくなる。</summary>
    internal void Reset(){
        this.Version++;
        this.Shelves.Clear();
        this.Glyphs.Clear();
        this.Images.Clear();
        this.Bottom=0;
        const int Size=4;
        var (X,Y,_)=this.Take(Size,Size,true)!.Value;
        var Pixels=new byte[Size*Size*4];
        Pixels.AsSpan().Fill(byte.MaxValue);
        this.Write(X,Y,Size,Size,Pixels);
        this.White=new Vector2(X+Size*0.5f,Y+Size*0.5f)/Side;
    }
    /// <summary>字の場所。もう入らなければ <see langword="null"/>。</summary>
    internal UiSpot?Of(FontAtlas Font,in FontGlyph Glyph){
        if(this.Glyphs.TryGetValue((Font,Glyph.CodePoint),out var Found)){ return Found; }
        var From=new Vector2(Glyph.U0*Font.AtlasWidth,Glyph.V0*Font.AtlasHeight);
        var To=new Vector2(Glyph.U1*Font.AtlasWidth,Glyph.V1*Font.AtlasHeight);
        var Left=(int)MathF.Floor(From.X+0.01f);
        var Top=(int)MathF.Floor(From.Y+0.01f);
        var Width=Math.Min((int)MathF.Ceiling(To.X-0.01f),Font.AtlasWidth)-Left;
        var Height=Math.Min((int)MathF.Ceiling(To.Y-0.01f),Font.AtlasHeight)-Top;
        // 隣の字がにじまないように、右と下を 1 点空ける。
        if(this.Take(Width+1,Height+1,false) is not { }Taken){ return null; }
        var (X,Y,Channel)=Taken;
        var Pixels=this.Read(X,Y,Width+1,Height+1);
        for(var Row=0;Row<=Height;Row++){
            for(var Column=0;Column<=Width;Column++){
                byte Value=0;
                if(Row<Height&&Column<Width){ Value=Font.Distance[(Top+Row)*Font.AtlasWidth+Left+Column]; }
                Pixels[(Row*(Width+1)+Column)*4+Channel]=Value;
            }
        }
        this.Write(X,Y,Width+1,Height+1,Pixels);
        var Shift=new Vector2(X-Left,Y-Top);
        return this.Glyphs[(Font,Glyph.CodePoint)]=new((From+Shift)/Side,(To+Shift)/Side,Channel);
    }
    /// <summary>小さな絵の場所。もう入らなければ <see langword="null"/>。</summary>
    internal UiSpot?Of(RenderTextureResource Image){
        if(this.Images.TryGetValue(Image,out var Found)){ return Found; }
        // 端の点を外側にも写し、隣の絵がにじまないようにする。
        var Width=Image.Width+2;
        var Height=Image.Height+2;
        if(this.Take(Width,Height,true) is not { }Taken){ return null; }
        var (X,Y,_)=Taken;
        var Pixels=new byte[Width*Height*4];
        for(var Row=0;Row<Height;Row++){
            for(var Column=0;Column<Width;Column++){
                var From=Math.Clamp(Row-1,0,Image.Height-1)*Image.Width+Math.Clamp(Column-1,0,Image.Width-1);
                Image.Pixels.Slice(From*4,4).CopyTo(Pixels.AsSpan((Row*Width+Column)*4));
            }
        }
        this.Write(X,Y,Width,Height,Pixels);
        var Place=new Vector2(X+1,Y+1);
        return this.Images[Image]=new(Place/Side,(Place+new Vector2(Image.Width,Image.Height))/Side,0);
    }
    /// <summary>変わった範囲を描画器へ送る。</summary>
    internal void Flush(UiSheetSend Send){
        var (Left,Top,Right,Bottom)=this.Changed;
        if(Right<=Left){ return; }
        Send(this.Texture,Left,Top,Right-Left,Bottom-Top,this.Read(Left,Top,Right-Left,Bottom-Top));
        this.Changed=default;
    }

    /// <summary>空いた場所を取る。高さの近い物を同じ段に並べる。</summary>
    private (int X,int Y,int Channel)?Take(int Width,int Height,bool IsImage){
        foreach(var Shelf in this.Shelves){
            if(Shelf.IsImage!=IsImage||Shelf.Height<Height||Shelf.Height>Height*3/2+8){ continue; }
            var Channel=Array.IndexOf(Shelf.Used,Shelf.Used.Min());
            if(Shelf.Used[Channel]+Width<=Side){ return On(Shelf,Channel); }
        }
        var Tall=(Height+7)/8*8;
        if(Width>Side||this.Bottom+Tall>Side){ return null; }
        var Added=new Shelf(this.Bottom,Tall,IsImage);
        this.Shelves.Add(Added);
        this.Bottom+=Tall;
        return On(Added,0);
        (int X,int Y,int Channel)On(Shelf Shelf,int Channel){
            var X=Shelf.Used[Channel];
            Shelf.Used[Channel]+=Width;
            // 絵は 4 つの成分を全部使う。
            if(IsImage){ Shelf.Used.AsSpan().Fill(X+Width); }
            return (X,Shelf.Y,Channel);
        }
    }
    private byte[]Read(int X,int Y,int Width,int Height){
        var Result=new byte[Width*Height*4];
        for(var Row=0;Row<Height;Row++){ this.Texture.Pixels.Slice(((Y+Row)*Side+X)*4,Width*4).CopyTo(Result.AsSpan(Row*Width*4)); }
        return Result;
    }
    private void Write(int X,int Y,int Width,int Height,byte[]Pixels){
        this.Texture.WriteRegion(X,Y,Width,Height,Pixels);
        var (Left,Top,Right,Bottom)=this.Changed;
        if(Right<=Left){ (Left,Top)=(X,Y); }
        this.Changed=(Math.Min(Left,X),Math.Min(Top,Y),Math.Max(Right,X+Width),Math.Max(Bottom,Y+Height));
    }
}
