using System.Numerics;
using CSharpGameEngine.Rendering;

namespace CSharpGameEngine.Entities.Tests;

public sealed class MovingShadowPageSpec {
    private readonly record struct DepthTile(Vector3 Low,Vector3 High);

    [Fact]
    public void OuterPageFallsBackToTheSceneMapUntilItsOriginalSlotIsUpdated(){
        var Window=new VirtualShadowPageWindow();
        var Box=new VirtualShadowBounds(1,new(-5,-1.2f,.9f),new(5,2.1f,1),true,true);
        // 詳細窓の外で新しく遮られる床の点。外側の窓にある枠にも更新待ちが生じる。
        var Point=new Vector3(-.37f,2.30f,0);
        void Draw()=>Window.Plan(default,Vector3.Zero,Vector3.UnitZ,75,.005f,[Box],5,new(4,4,0),3);
        int OuterSlot(){
            var P=Vector3.Transform(Point,Window.Projection);
            int I=(int)((P.X+1)*(.5f*VirtualShadowPageWindow.Side));
            int J=(int)((P.Y+1)*(.5f*VirtualShadowPageWindow.Side));
            return Window.PageSlots[J*VirtualShadowPageWindow.Side+I];
        }

        Draw();
        var Original=OuterSlot();
        Assert.True(Original>0);
        Assert.True(Vector3.Transform(Point,Window.DetailProjection).X < -1);
        var Motion=new Vector3(0,.4f,0);
        Box=Box with { Minimum=Box.Minimum+Motion,Maximum=Box.Maximum+Motion };
        Draw();
        Assert.Equal(12,Window.PagesToRender.Count);
        Assert.True(Window.HasPendingPages);
        Assert.Equal(0,OuterSlot());
        Draw();
        Assert.Equal(Original,OuterSlot());
        Assert.False(Window.HasPendingPages);
    }

    [Fact]
    public void MovingCasterNeverLeavesItsPreviousDepthInEitherWindow(){
        var Window=new VirtualShadowPageWindow();
        var Tiles=new DepthTile[VirtualShadowPageWindow.Capacity];
        var Anchor=new VirtualShadowAnchor(3000000000,-4000000000,0,new(64,128,0));
        var CameraOffset=Vector3.Zero;
        var Box=new VirtualShadowBounds(1,new(-.83f,-.88f,.9f),new(.72f,.89f,1),true,true);
        var Light=Vector3.UnitZ;

        void Draw(){
            Window.Plan(Anchor,-CameraOffset,Light,75,.005f,[Box],5,-CameraOffset,3);
            foreach(var Page in Window.PagesToRender){
                // 各枠には描画した時点の遮蔽物の範囲と深度を残す。
                var A=Vector3.Transform(Box.Minimum,Page.Projection);
                var B=Vector3.Transform(Box.Maximum,Page.Projection);
                Tiles[Page.PhysicalIndex]=new(Vector3.Min(A,B),Vector3.Max(A,B));
            }
        }
        bool? Sample(Vector3 Receiver,ReadOnlySpan<int> Slots,int Side,Matrix4x4 Projection){
            var P=Vector3.Transform(Receiver,Projection);
            float X=(P.X+1)*(.5f*Side),Y=(P.Y+1)*(.5f*Side);
            int I=(int)MathF.Floor(X),J=(int)MathF.Floor(Y);
            if((uint)I>=Side||(uint)J>=Side||Slots[J*Side+I]==0){return null;}
            var Tile=Tiles[Slots[J*Side+I]-1];
            var U=(X-I)*2-1;
            var V=(Y-J)*2-1;
            return U>=Tile.Low.X&&U<=Tile.High.X&&V>=Tile.Low.Y&&V<=Tile.High.Y&&P.Z>Tile.Low.Z;
        }
        Draw();
        Assert.True(Window.PagesToRender.Count>12);
        Assert.False(Window.HasPendingPages);
        Draw();
        Assert.Empty(Window.PagesToRender);

        // カメラが動いても、同じ論理セルの世界の点とページは一致する。
        CameraOffset=new(.23f,.14f,.125f);
        Anchor=Anchor with { DrawingOriginOffset=Anchor.DrawingOriginOffset+CameraOffset };
        Box=Box with { Minimum=Box.Minimum-CameraOffset,Maximum=Box.Maximum-CameraOffset };
        Draw();
        Assert.Empty(Window.PagesToRender);

        var Motion=new Vector3(.24f,0,0);
        Box=Box with { Minimum=Box.Minimum+Motion,Maximum=Box.Maximum+Motion };
        Draw();
        Assert.Equal(12,Window.PagesToRender.Count);
        Assert.True(Window.HasPendingPages);
        var OldPositionErrors=0;
        var NewPositionErrors=0;
        var ViaOuter=0;
        for(int Row=0;Row<16;Row++){
            foreach(var OldPosition in new[]{true,false}){
                var Point=new Vector3(OldPosition?-.70f:.83f,(Row-7.5f)*.11f,0)-CameraOffset;
                var Expected=!OldPosition;
                var Detail=Sample(Point,Window.DetailPageSlots,VirtualShadowPageWindow.DetailSide,Window.DetailProjection);
                var Outer=Sample(Point,Window.PageSlots,VirtualShadowPageWindow.Side,Window.Projection);
                if(Detail is null&&Outer.HasValue){ViaOuter++;}
                // 外側の深度もブレンドやフォールバックで直接読まれる。同フレームの粗影をオラクルとする。
                if((Outer.HasValue&&Outer!=Expected)||(Detail.HasValue&&Detail!=Expected)){
                    if(OldPosition){OldPositionErrors++;}else{NewPositionErrors++;}
                }
            }
        }
        Assert.True(OldPositionErrors==0&&NewPositionErrors==0,
            $"Old-position shadow errors: {OldPositionErrors}, new-position shadow errors: {NewPositionErrors}");
        Assert.True(ViaOuter>0);
        var Drains=0;
        while(Window.HasPendingPages){
            Draw();
            Assert.InRange(Window.PagesToRender.Count,1,12);
            Assert.InRange(++Drains,1,4);
        }
        Draw();
        Assert.Empty(Window.PagesToRender);
    }
}
