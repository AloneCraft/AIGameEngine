namespace AIGameEngine.Authoring.Dcc;

public static partial class DccAiCommandService{
    private static readonly string[] Motifs=["gem","heart","sword","shield","potion"];

    /// <summary>決まった柄のドット絵を作る。編集データも残すので、Studio のドット絵で続きから直せる。</summary>
    public static DccAiSpriteResult GenerateSprite(
        GameWorkspace Workspace,
        string GameName,
        string AssetName,
        string Motif="gem",
        string ColorHex="#9A6CFF",
        int Size=16,
        bool PlaceInScene=true,
        string? ScenePath=null,
        DccOpenScenePlacer? OpenScene=null){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        if(Size is <8 or >64){throw new ArgumentException($"ドット絵の大きさは 8 から 64 までです。指定された値: {Size}");}
        var Shape="gem";
        if(!string.IsNullOrWhiteSpace(Motif)){Shape=Motif.Trim().ToLowerInvariant();}
        if(!Motifs.Contains(Shape)){throw new ArgumentException($"柄「{Motif}」はありません。使える柄: {string.Join(", ",Motifs)}");}
        var GameDir=Workspace.GameDirectory(GameName);
        var Name=FreePixelName(GameDir,DccAssetBridge.SanitizeFileStem(AssetName,"dcc_sprite"));
        var Color=DccColor.Parse(ColorHex);
        static byte Shift(byte Value,int By)=>(byte)Math.Clamp(Value+By,0,255);
        var Recipe=DccPixelRecipe.Create(Name,Size,Size,[
            new(0,0,0,0),
            new(24,20,34,255),
            Color,
            new(Shift(Color.R,55),Shift(Color.G,55),Shift(Color.B,55),255),
            new(Shift(Color.R,-55),Shift(Color.G,-55),Shift(Color.B,-55),255)
        ]);
        PaintMotif(new DccPixelLayer{Name="Frame",Width=Size,Height=Size,Indices=Recipe.Frames[0]},Shape);
        var Saved=DccAssetBridge.SavePixelAsset(GameDir,Recipe);
        string? PlacedScene=null;
        if(PlaceInScene){PlacedScene=PlaceInto(Workspace,GameName,ScenePath,Doc=>DccSurfaceScene.PlaceSprite(Doc,Name,Saved.RelativePath,Recipe),OpenScene);}
        var Summary=$"ドット絵を作りました: {Saved.RelativePath}（{Shape}、{Size}×{Size} 点、色 {DccColor.ToHex(Color)}）。Studio のドット絵で「{Name}」を開くと続きから直せます"+PlacedText(PlaceInScene,PlacedScene);
        return new DccAiSpriteResult(Saved.RelativePath,Name,Shape,Size,Size,Summary);
    }

    public static DccAiTextureStudioResult GenerateSeamlessTexture(
        GameWorkspace Workspace,
        string GameName,
        string AssetName="StoneBrickTile",
        string Preset="stone",
        int Resolution=64){
        ArgumentNullException.ThrowIfNull(Workspace);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var GameDir=Workspace.GameDirectory(GameName);
        var Name=DccRecipeFiles.FreeName(GameDir,DccTextureStudioRecipe.Folder,DccTextureStudioRecipe.Suffix,DccAssetBridge.SanitizeFileStem(AssetName,"dcc_texture"));
        var Recipe=DccTextureStudioRecipe.CreatePreset(Preset,Name);
        Recipe.Resolution=Resolution;
        var Set=DccTextureStudioEngine.Generate(Recipe);
        var Saved=DccAssetBridge.SaveTextureStudioAsset(GameDir,Recipe,Set);
        var Summary=$"画像を作りました: {Set.Summary}。ゲームで使うファイル: {Saved.SidecarRelativePaths[^1]}";
        return new DccAiTextureStudioResult(Saved.RelativePath,Saved.SidecarRelativePaths,Name,Recipe.Kind.ToString(),Set.SeamError,Set.IsSeamless,Summary);
    }

    /// <summary>編集データも、ほかから取り込んだ PNG も上書きしない名前。</summary>
    private static string FreePixelName(string GameDirectory,string Name){
        var Free=Name;
        for(var Number=2;File.Exists(DccRecipeFiles.Target(GameDirectory,DccPixelRecipe.Folder,DccPixelRecipe.Suffix,Free))||
            File.Exists(Path.Combine(GameDirectory,DccAssetBridge.PixelPicturePath(Free)));Number++){
            Free=Name+Number;
        }
        return Free;
    }

    private static void PaintMotif(DccPixelLayer Layer,string Motif){
        var W=Layer.Width;
        var H=Layer.Height;
        var HalfW=W/2;
        for(var Y=1;Y<H-1;Y++){
            var Ny=(float)Y/(H-1)*2f-1f;
            for(var X=1;X<HalfW;X++){
                var Nx=(float)X/(W-1)*2f-1f;
                var Dist=MathF.Sqrt(Nx*Nx+Ny*Ny);
                byte PaletteIdx=0;
                if(Motif=="heart"){
                    var Eq=MathF.Pow(Nx*Nx+Ny*Ny-0.42f,3f)-Nx*Nx*MathF.Pow(-Ny,3f)*2.8f;
                    if(Eq<=0.02f){PaletteIdx=(byte)(Eq>-0.04f?1:(Ny<0f?3:2));}
                }else if(Motif=="sword"){
                    if(MathF.Abs(Nx)<0.14f&&Ny>-0.75f&&Ny<0.4f){PaletteIdx=(byte)(Nx<-0.04f?3:2);}
                    else if(MathF.Abs(Ny-0.38f)<0.10f&&MathF.Abs(Nx)<0.48f){PaletteIdx=4;}
                    else if(MathF.Abs(Nx)<0.10f&&Ny>=0.4f&&Ny<0.82f){PaletteIdx=1;}
                }else if(Motif=="shield"){
                    if(MathF.Abs(Nx)<0.68f*(1f-MathF.Max(0f,Ny)*0.7f)&&Ny>-0.72f&&Ny<0.78f){
                        PaletteIdx=(byte)(MathF.Abs(Nx)>0.52f*(1f-MathF.Max(0f,Ny)*0.7f)?1:(Ny<0f?3:2));
                    }
                }else if(Motif=="potion"){
                    if(MathF.Abs(Nx)<0.18f&&Ny>-0.75f&&Ny<-0.32f){PaletteIdx=4;}
                    else if(MathF.Sqrt(Nx*Nx+(Ny-0.18f)*(Ny-0.18f))<0.55f){
                        PaletteIdx=(byte)(MathF.Sqrt(Nx*Nx+(Ny-0.18f)*(Ny-0.18f))>0.44f?1:(Ny<0.1f?3:2));
                    }
                }else{
                    var Manhattan=MathF.Abs(Nx)+MathF.Abs(Ny);
                    if(Manhattan<0.82f){PaletteIdx=(byte)(Manhattan>0.68f?1:(Ny<0f?3:2));}
                }
                if(PaletteIdx!=0){
                    Layer.SetPixel(X,Y,PaletteIdx,MirrorX:true);
                }
            }
        }
    }
}
