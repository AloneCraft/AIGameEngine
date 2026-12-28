using AIGameEngine.Authoring.Dcc;

namespace AuthoringTests;

public sealed class DccPixelEditorSpec {
    private static DccPixelCanvas CreateCanvas(){
        return new DccPixelCanvas{
            Width=8,
            Height=8,
            Palette=new DccPixelPalette{
                Colors=[
                    new DccRgba8(0,0,0,0),
                    new DccRgba8(40,120,220,255),
                    new DccRgba8(240,200,80,255),
                    new DccRgba8(20,20,30,255)
                ]
            },
            Layers=[
                new DccPixelLayer{Name="Body",Width=8,Height=8,Indices=new byte[64]},
                new DccPixelLayer{Name="Highlight",Width=8,Height=8,Indices=new byte[64]}
            ]
        };
    }

    [Fact,Trait("Category","Unit")]public void DrawingAndLayers_PreserveExactPaletteColorsWithZeroBleed(){
        var Canvas=CreateCanvas();
        Canvas.Layers[0].SetPixel(1,2,1,MirrorX:true);
        Canvas.Layers[1].SetPixel(1,2,2,MirrorX:false);
        var Pixels=Canvas.FlattenRgba8();
        {
            //対称描画で(1,2)と(6,2)に塗られ、上レイヤーの(1,2)だけ色2で上書きされる
            Assert.Equal(new DccRgba8(240,200,80,255),Pixels[2*8+1]);
            Assert.Equal(new DccRgba8(40,120,220,255),Pixels[2*8+6]);
            Assert.Equal(new DccRgba8(0,0,0,0),Pixels[0]);
            Assert.True(Canvas.HasOnlyPaletteColors(Pixels));
        }
        {
            //パレットを差し替えるだけで非破壊にカラーバリエーションへ変わる
            Canvas.Palette.Colors[1]=new DccRgba8(220,50,60,255);
            var Swapped=Canvas.FlattenRgba8();
            Assert.Equal(new DccRgba8(220,50,60,255),Swapped[2*8+6]);
        }
    }

    [Fact,Trait("Category","Unit")]public void FloodFill_FillsConnectedRegionOnly(){
        var Canvas=CreateCanvas();
        for(var Y=0;Y<8;Y++){
            Canvas.Layers[0].SetPixel(4,Y,3);
        }
        Canvas.Layers[0].FloodFill(0,0,1);
        var Pixels=Canvas.FlattenRgba8();
        Assert.Equal(Canvas.Palette.Colors[1],Pixels[0]);
        Assert.Equal(Canvas.Palette.Colors[1],Pixels[7*8+3]);
        Assert.Equal(Canvas.Palette.Colors[3],Pixels[0*8+4]);
        Assert.Equal(Canvas.Palette.Colors[0],Pixels[0*8+5]);
    }

    [Fact,Trait("Category","Unit")]public void SpriteTimeline_AdvancesDeterministicallyByFixedTick(){
        var Walk=new DccSpriteAnimation("Walk",FrameCount:4,TicksPerFrame:6,Loop:true);
        var Attack=new DccSpriteAnimation("Attack",FrameCount:4,TicksPerFrame:6,Loop:false);
        Assert.Equal(0,DccSpriteTimeline.EvaluateFrameIndex(Walk,0));
        Assert.Equal(1,DccSpriteTimeline.EvaluateFrameIndex(Walk,6));
        Assert.Equal(0,DccSpriteTimeline.EvaluateFrameIndex(Walk,24));
        Assert.Equal(3,DccSpriteTimeline.EvaluateFrameIndex(Attack,100));
    }
}
