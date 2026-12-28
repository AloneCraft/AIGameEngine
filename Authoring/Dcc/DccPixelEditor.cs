namespace AIGameEngine.Authoring.Dcc;

public readonly record struct DccRgba8(byte R,byte G,byte B,byte A);

public sealed class DccPixelPalette {
    public List<DccRgba8> Colors { get; set; }=[new DccRgba8(0,0,0,0)];
}

public sealed class DccPixelLayer {
    public required string Name { get; set; }
    public bool Visible { get; set; }=true;
    public int Width { get; init; }
    public int Height { get; init; }
    public byte[] Indices { get; init; }=[];

    public void SetPixel(int X,int Y,byte ColorIndex,bool MirrorX=false){
        if(X>=0&&X<this.Width&&Y>=0&&Y<this.Height){
            this.Indices[Y*this.Width+X]=ColorIndex;
        }
        if(MirrorX){
            var Mx=this.Width-1-X;
            if(Mx>=0&&Mx<this.Width&&Y>=0&&Y<this.Height){
                this.Indices[Y*this.Width+Mx]=ColorIndex;
            }
        }
    }

    public void FloodFill(int StartX,int StartY,byte ColorIndex){
        if(StartX<0||StartX>=this.Width||StartY<0||StartY>=this.Height){
            return;
        }
        var Target=this.Indices[StartY*this.Width+StartX];
        if(Target==ColorIndex){
            return;
        }
        var Queue=new Queue<(int X,int Y)>();
        Queue.Enqueue((StartX,StartY));
        this.Indices[StartY*this.Width+StartX]=ColorIndex;
        while(Queue.Count>0){
            var (Cx,Cy)=Queue.Dequeue();
            TryEnqueue(Cx-1,Cy,Target,ColorIndex,Queue);
            TryEnqueue(Cx+1,Cy,Target,ColorIndex,Queue);
            TryEnqueue(Cx,Cy-1,Target,ColorIndex,Queue);
            TryEnqueue(Cx,Cy+1,Target,ColorIndex,Queue);
        }
    }

    private void TryEnqueue(int X,int Y,byte Target,byte Replacement,Queue<(int X,int Y)> Queue){
        if(X<0||X>=this.Width||Y<0||Y>=this.Height){
            return;
        }
        var Offset=Y*this.Width+X;
        if(this.Indices[Offset]!=Target){
            return;
        }
        this.Indices[Offset]=Replacement;
        Queue.Enqueue((X,Y));
    }
}

public sealed class DccPixelCanvas {
    public int Width { get; init; }
    public int Height { get; init; }
    public DccPixelPalette Palette { get; set; }=new();
    public List<DccPixelLayer> Layers { get; set; }=[];

    public DccRgba8[] FlattenRgba8(){
        var Total=this.Width*this.Height;
        var Output=new DccRgba8[Total];
        for(var Index=0;Index<Total;Index++){
            var FinalColor=this.Palette.Colors[0];
            foreach(var Layer in this.Layers){
                if(!Layer.Visible||Index>=Layer.Indices.Length){
                    continue;
                }
                var PaletteIndex=Layer.Indices[Index];
                if(PaletteIndex==0||PaletteIndex>=this.Palette.Colors.Count){
                    continue;
                }
                FinalColor=this.Palette.Colors[PaletteIndex];
            }
            Output[Index]=FinalColor;
        }
        return Output;
    }

    public bool HasOnlyPaletteColors(DccRgba8[] Pixels){
        ArgumentNullException.ThrowIfNull(Pixels);
        var Allowed=new HashSet<DccRgba8>(this.Palette.Colors);
        foreach(var Pixel in Pixels){
            if(!Allowed.Contains(Pixel)){
                return false;
            }
        }
        return true;
    }
}

public sealed record DccSpriteAnimation(string Name,int FrameCount,int TicksPerFrame,bool Loop);

public static class DccSpriteTimeline {
    public static int EvaluateFrameIndex(DccSpriteAnimation Animation,long CurrentTick){
        ArgumentNullException.ThrowIfNull(Animation);
        if(Animation.FrameCount<=1||Animation.TicksPerFrame<=0){
            return 0;
        }
        var SafeTick=Math.Max(0L,CurrentTick);
        var Step=SafeTick/Animation.TicksPerFrame;
        if(Animation.Loop){
            return (int)(Step%Animation.FrameCount);
        }
        return (int)Math.Min(Step,Animation.FrameCount-1);
    }
}
