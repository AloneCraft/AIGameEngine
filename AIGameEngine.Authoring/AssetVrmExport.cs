namespace AIGameEngine.Authoring;

public sealed partial class GameWorkspace {
    public static bool CanExportVrmAvatar(AssetSource Source,ImportedAsset Item)=>
        ValidAssetId(Source.Id)&&Item.HasSkin&&Item.AssetPath==$"Assets/Imported/{Source.Id}/{Item.Id}.glb"&&
        (Item.Id==AssetId("vrm-avatar")||Item.Id==AssetId("humanoid-avatar"));

    public static bool VrmExportNeedsMetadata(ImportedAsset Item)=>Item.Id!=AssetId("vrm-avatar");

    public void ExportVrmAvatar(string Game,AssetSource Source,ImportedAsset Item,string Output,VrmAvatarMetadata? Metadata,
        CancellationToken Token=default){
        if(!CanExportVrmAvatar(Source,Item)){throw new InvalidOperationException("アセット一覧からアバター全体を選択してください。");}
        Output=Path.GetFullPath(Output);
        if(!Path.GetExtension(Output).Equals(".vrm",StringComparison.OrdinalIgnoreCase)){
            throw new InvalidOperationException("出力先の拡張子を .vrm にしてください。");
        }
        if(File.Exists(Output)){throw new IOException("出力先にファイルがあります。別名を指定してください。");}
        var Project=this.Open(Game);
        using var Lease=new FileStream(Path.Combine(Project,".authoring.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        if(!this.ImportedAssets(Game).Any(Registered=>Registered.Id==Source.Id&&Registered.Path==Source.Path&&
            Registered.Children.Any(Asset=>Asset.Id==Item.Id&&CanExportVrmAvatar(Registered,Asset)))){
            throw new IOException("アバターの登録内容が変更されました。素材一覧を更新してください。");
        }
        var Folder=Path.Combine(this.AssetImportDirectory(Game),Source.Id);
        var Input=Path.Combine(Folder,Item.Id+".glb");
        if(!PathIsOrdinary(Folder)||!PathIsOrdinary(Input)){throw new IOException("リンクした素材は書き出せません。");}
        Token.ThrowIfCancellationRequested();
        var Destination=Directory.CreateDirectory(Path.GetDirectoryName(Output)!).FullName;
        var Pending=Path.Combine(Destination,".vrm-export-"+Guid.NewGuid().ToString("N")+".tmp");
        try {
            AssetGltf.Read(Input).WriteVrm(Pending,Metadata);
            Token.ThrowIfCancellationRequested();
            File.Move(Pending,Output);
        }finally{
            File.Delete(Pending);
        }
    }
}
