namespace AIGameEngine.Contracts;
public static class ImageOutputIdentity{
    public static SubAssetId GetSubAssetId(this ImageOutputSettings Output){
        SubAssetKind 選んだ値;
        if(Output.Kind==ImageOutputKind.Image){
            選んだ値=SubAssetKind.Image;
        }else{
            選んだ値=SubAssetKind.Texture;
        }
        return SubAssetIdentity.Derive(選んだ値,Output.Key);
    }
}
