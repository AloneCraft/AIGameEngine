namespace CSharpGameEngine.Authoring;
/// <summary>
/// 型付きのアセット参照(ADR-0077)。<c>Assets/</c>の下のファイルごとに、Source Generatorが<c>Assets.Sounds.Jump</c>のような
/// 静的メンバーを作る。ファイルが無い・名前を打ち間違えるとコンパイルエラーになり、サウンドを渡すところにモデルは渡せない。
/// 中身はプロジェクト相対のパス(<c>Assets/Sounds/Jump.wav</c>)で、文字列への暗黙の変換を持つ。
/// </summary>
public readonly struct SoundAsset(string Path) {
    public readonly string Path=Path;
    public static implicit operator string(SoundAsset Asset)=>Asset.Path;
    public override string ToString()=>this.Path;
}
/// <summary>メッシュ・骨格・アニメーションのクリップ(<c>.glb</c>/<c>.gltf</c>/<c>.fbx</c>)。</summary>
public readonly struct ModelAsset(string Path) {
    public readonly string Path=Path;
    public static implicit operator string(ModelAsset Asset)=>Asset.Path;
    public override string ToString()=>this.Path;
}
/// <summary>画像(<c>.png</c>/<c>.jpg</c>)。</summary>
public readonly struct TextureAsset(string Path) {
    public readonly string Path=Path;
    public static implicit operator string(TextureAsset Asset)=>Asset.Path;
    public override string ToString()=>this.Path;
}

/// <summary>GPUテクスチャとは別個の、エンコード済みソース画像出力。</summary>
public readonly struct ImageAsset(string Path) {
    public readonly string Path=Path;
    public override string ToString()=>this.Path;
}
/// <summary>焼いたフォント(<c>.cgefont</c>。<c>Cge font</c> が TrueType から作る)。<c>ScreenText.Font</c> に渡すパスになる(ADR-0078/M0104)。</summary>
public readonly struct FontAsset(string Path) {
    public readonly string Path=Path;
    public static implicit operator string(FontAsset Asset)=>Asset.Path;
    public override string ToString()=>this.Path;
}
/// <summary>状態木・時間割・動きの一覧など、部品が読む JSON のファイル。</summary>
public readonly struct JsonAsset(string Path) {
    public readonly string Path=Path;
    public static implicit operator string(JsonAsset Asset)=>Asset.Path;
    public override string ToString()=>this.Path;
}
/// <summary><c>SurfaceMaterial.Program</c> が読む、表面を求める計算(<c>.cgesurface</c>)。</summary>
public readonly struct MaterialProgramAsset(string Path) {
    public readonly string Path=Path;
    public static implicit operator string(MaterialProgramAsset Asset)=>Asset.Path;
    public override string ToString()=>this.Path;
}
/// <summary><c>GpuComputes.Program</c> が読む、GPU の計算(<c>.cgecompute</c>)。</summary>
public readonly struct ComputeProgramAsset(string Path) {
    public readonly string Path=Path;
    public static implicit operator string(ComputeProgramAsset Asset)=>Asset.Path;
    public override string ToString()=>this.Path;
}
/// <summary><c>PlacedMeshes</c> が読む、置き方の並び(<c>.cgeplaces</c>)。</summary>
public readonly struct PlacementsAsset(string Path) {
    public readonly string Path=Path;
    public static implicit operator string(PlacementsAsset Asset)=>Asset.Path;
    public override string ToString()=>this.Path;
}
/// <summary><c>SkinnedCloth.Asset</c> が読む、体に付いた布(<c>.cgecloth</c>)。</summary>
public readonly struct ClothGarmentAsset(string Path) {
    public readonly string Path=Path;
    public static implicit operator string(ClothGarmentAsset Asset)=>Asset.Path;
    public override string ToString()=>this.Path;
}
/// <summary><c>Hair.Asset</c> が読む、毛筋の並び(<c>.cgehair</c>)。</summary>
public readonly struct HairStrandsAsset(string Path) {
    public readonly string Path=Path;
    public static implicit operator string(HairStrandsAsset Asset)=>Asset.Path;
    public override string ToString()=>this.Path;
}
