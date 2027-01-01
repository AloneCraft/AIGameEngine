using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;

namespace AIGameEngine.AuthoringTests;

public sealed class DccCanvasFitTests{
    [Fact,Trait("Category","Unit")]public void TryLocate(){
        {
            //横に長い枠では、正方形の絵は中央に入る。左右の余白を押しても、絵の端にはならない
            Assert.False(DccCanvasFit.TryLocate(99,50,400,200,1,1,out _));
            Assert.False(DccCanvasFit.TryLocate(301,50,400,200,1,1,out _));
            Assert.True(DccCanvasFit.TryLocate(100,50,400,200,1,1,out var Left));
            Assert.Equal((0f,0.25f),Left);
            Assert.True(DccCanvasFit.TryLocate(200,100,400,200,1,1,out var Middle));
            Assert.Equal((0.5f,0.5f),Middle);
        }
        {
            //縦に長い枠では、上下が余白になる
            Assert.False(DccCanvasFit.TryLocate(50,20,100,200,1,1,out _));
            Assert.True(DccCanvasFit.TryLocate(50,50,100,200,1,1,out var Top));
            Assert.Equal((0.5f,0f),Top);
        }
        {
            //まだ大きさが決まっていない枠では、どこも押せない
            Assert.False(DccCanvasFit.TryLocate(0,0,0,0,1,1,out _));
        }
    }
}

public sealed class DccPixelSessionTests:IDisposable{
    private readonly string GameDir=Path.Combine(Path.GetTempPath(),"aige_dcc_pixel_"+Guid.NewGuid().ToString("N"));
    private static readonly Document Scene=new("Scenes/Test.json","""{"schemaVersion":3,"root":{"id":"11111111-1111-4111-8111-111111111111","name":"根","components":[],"children":[]}}""","r1");
    private static readonly DccRgba8[] Colors=[new(0,0,0,0),new(255,0,0,255),new(0,0,255,255)];

    public DccPixelSessionTests()=>Directory.CreateDirectory(this.GameDir);
    public void Dispose()=>Directory.Delete(this.GameDir,recursive:true);

    private static DccPixelSession New(int Width=8,int Height=8)=>new(DccPixelRecipe.Create("主人公",Width,Height,Colors));

    [Fact,Trait("Category","Unit")]public void BeginStroke(){
        //押してから離すまでが、元に戻す 1 回分になる
        var Session=New();
        Session.BeginStroke();
        Session.PaintLine(0,0,7,0,1,Mirror:false);
        Session.EndStroke();
        Assert.All(Session.Recipe.Frames[0][..8],static Dot=>Assert.Equal(1,Dot));
        Assert.True(Session.Undo());
        Assert.All(Session.Recipe.Frames[0],static Dot=>Assert.Equal(0,Dot));
        Assert.False(Session.CanUndo);
        Assert.True(Session.Redo());
        Assert.Equal(1,Session.Recipe.Frames[0][7]);
        //何も変わらなかった筆は、記録に残らない
        Session.BeginStroke();
        Session.EndStroke();
        Assert.True(Session.Undo());
        Assert.False(Session.Undo());
    }

    [Fact,Trait("Category","Unit")]public void Fill(){
        //真ん中の線で左右に分かれた絵でも、左右対称なら両側が塗られる
        var Session=New(9,4);
        Session.BeginStroke();
        Session.PaintLine(4,0,4,3,2,Mirror:false);
        Session.EndStroke();
        Session.Fill(0,0,1,Mirror:true);
        Assert.Equal(1,Session.Recipe.Frames[0][8]);
        Assert.Equal(2,Session.Recipe.Frames[0][4]);
        Session.Undo();
        Session.Fill(0,0,1,Mirror:false);
        Assert.Equal(0,Session.Recipe.Frames[0][8]);
    }

    [Fact,Trait("Category","Unit")]public void Resize(){
        var Session=New(4,4);
        Session.Fill(0,0,1,Mirror:false);
        Session.AddFrame(Copy:true);
        Session.Resize(6,2);
        Assert.Equal((6,2,2),(Session.Recipe.Width,Session.Recipe.Height,Session.Recipe.Frames.Count));
        Assert.All(Session.Recipe.Frames,static Frame=>Assert.Equal<byte>([1,1,1,1,0,0,1,1,1,1,0,0],Frame));
        Session.Undo();
        Assert.Equal((4,4),(Session.Recipe.Width,Session.Recipe.Height));
        Assert.Throws<InvalidOperationException>(()=>Session.Resize(0,4));
        Assert.Throws<InvalidOperationException>(()=>Session.Resize(4,1000));
    }

    [Fact,Trait("Category","Unit")]public void RemoveFrame(){
        var Session=New();
        Assert.Throws<InvalidOperationException>(Session.RemoveFrame);
        Session.AddFrame(Copy:false);
        Assert.Equal(1,Session.ActiveFrame);
        Session.RemoveFrame();
        Assert.Equal((0,1),(Session.ActiveFrame,Session.Recipe.Frames.Count));
        Session.Undo();
        Assert.Equal(2,Session.Recipe.Frames.Count);
    }

    [Fact,Trait("Category","Unit")]public void Import(){
        {
            //横に 2 コマ並んだ画像を読むと、2 コマになる。薄い点は透明になる
            var Session=New();
            Session.Import(4,1,[255,0,0,255, 0,255,0,255, 0,0,255,255, 9,9,9,20],Columns:2);
            Assert.Equal((2,1,2),(Session.Recipe.Width,Session.Recipe.Height,Session.Recipe.Frames.Count));
            Assert.Equal<byte>([255,0,0,255,0,255,0,255],Session.Recipe.FrameRgba(0));
            Assert.Equal<byte>([0,0,255,255,0,0,0,0],Session.Recipe.FrameRgba(1));
            Session.Undo();
            Assert.Equal(8,Session.Recipe.Width);
        }
        {
            //色が多すぎる画像も、近い色にまとめて読める
            var Rgba=new byte[64*64*4];
            for(var Dot=0;Dot<64*64;Dot++){
                Rgba[Dot*4]=(byte)(Dot%64*4);
                Rgba[Dot*4+1]=(byte)(Dot/64*4);
                Rgba[Dot*4+3]=255;
            }
            var Session=New();
            Session.Import(64,64,Rgba);
            Assert.InRange(Session.Recipe.Palette.Count,2,256);
            var Shown=Session.Recipe.FrameRgba(0);
            for(var Index=0;Index<Rgba.Length;Index++){Assert.InRange(Shown[Index]-Rgba[Index],-32,32);}
        }
        {
            //等しく分けられない画像と、大きすぎる画像は断る
            var Session=New();
            Assert.Throws<InvalidOperationException>(()=>Session.Import(5,1,new byte[20],Columns:2));
            Assert.Throws<InvalidOperationException>(()=>Session.Import(300,1,new byte[1200]));
        }
    }

    [Fact,Trait("Category","Unit")]public void SavePixelAsset(){
        var Session=New();
        Session.Fill(0,0,1,Mirror:false);
        Session.AddFrame(Copy:false);
        Session.Recipe.ExportScale=2;
        var Saved=DccAssetBridge.SavePixelAsset(this.GameDir,Session.Recipe);
        Assert.Equal("Assets/Sprites/主人公.png",Saved.RelativePath);
        //PNG には、2 コマが左から並ぶ
        var Picture=StbImageSharp.ImageResult.FromMemory(File.ReadAllBytes(Saved.FullPath),StbImageSharp.ColorComponents.RedGreenBlueAlpha);
        Assert.Equal((32,16),(Picture.Width,Picture.Height));
        Assert.Equal<byte>([255,0,0,255],Picture.Data[((15*32+15)*4)..((15*32+16)*4)]);
        Assert.Equal(0,Picture.Data[16*4+3]);
        //開き直して、続きから保存できる
        var Opened=DccPixelRecipe.ReadJson(File.ReadAllText(Path.Combine(this.GameDir,Saved.SidecarRelativePaths[0])));
        Assert.Equal(Session.Recipe.Frames,Opened.Frames);
        Assert.Equal(Session.Recipe.Palette,Opened.Palette);
        DccAssetBridge.SavePixelAsset(this.GameDir,Opened);
        Assert.Throws<InvalidDataException>(()=>DccPixelRecipe.ReadJson("""{"name":"壊れ","width":4,"height":4,"frames":["AAA="]}"""));
        //ほかの道具で直した PNG は消さない
        File.WriteAllText(Saved.FullPath,"直した絵");
        Assert.Throws<InvalidOperationException>(()=>DccAssetBridge.SavePixelAsset(this.GameDir,Opened));
        Assert.Equal("直した絵",File.ReadAllText(Saved.FullPath));
    }

    [Fact,Trait("Category","Unit")]public void PlaceSprite(){
        var Session=New();
        var (Text,Id)=DccSurfaceScene.PlaceSprite(Scene,"主人公","Assets/Sprites/主人公.png",Session.Recipe);
        //人が直した大きさ、場所、裏返しは、置き直しても残る
        var Edited=JsonNode.Parse(Text)!;
        var Parts=Edited["root"]!["children"]![0]!["components"]!.AsArray();
        Parts[0]!["members"]!["Position"]!["R"]=4;
        Parts[1]!["members"]!["Width"]=3;
        Parts[1]!["members"]!["Height"]=3;
        Parts[1]!["members"]!["FlipX"]=true;
        Session.AddFrame(Copy:true);
        var (Again,Same)=DccSurfaceScene.PlaceSprite(Scene with{Text=Edited.ToJsonString()},"主人公","Assets/Sprites/主人公.png",Session.Recipe);
        Assert.Equal(Id,Same);
        var Kept=Assert.Single(JsonNode.Parse(Again)!["root"]!["children"]!.AsArray())!["components"]!;
        Assert.Equal(4,(int)Kept[0]!["members"]!["Position"]!["R"]!);
        var Sprite=Kept[1]!["members"]!;
        Assert.Equal((3m,true,2,2),((decimal)Sprite["Width"]!,(bool)Sprite["FlipX"]!,(int)Sprite["Columns"]!,(int)Sprite["Count"]!));
        //絵の縦横の比を変えた時だけ、幅を直す
        Session.Resize(16,8);
        var (Wider,_)=DccSurfaceScene.PlaceSprite(Scene with{Text=Again},"主人公","Assets/Sprites/主人公.png",Session.Recipe);
        Assert.Equal(6m,(decimal)JsonNode.Parse(Wider)!["root"]!["children"]![0]!["components"]![1]!["members"]!["Width"]!);
    }

    [Fact,Trait("Category","Unit")]public void SetPalette(){
        //絵の番号は変えず、色の組だけを取り替える。組より多い色は残り、1 回で元に戻る
        var Session=New();
        Session.BeginStroke();
        Session.Paint(0,0,2,Mirror:false);
        Session.EndStroke();
        Session.SetPalette([new(0,0,0,0),new(0,255,0,255)]);
        Assert.Equal([new(0,0,0,0),new(0,255,0,255),Colors[2]],Session.Recipe.Palette);
        Assert.Equal(2,Session.Recipe.Frames[0][0]);
        Assert.True(Session.Undo());
        Assert.Equal(Colors,Session.Recipe.Palette);
    }
}
