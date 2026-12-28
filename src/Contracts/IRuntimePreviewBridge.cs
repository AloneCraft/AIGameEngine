namespace CSharpGameEngine.Contracts;

/// <summary>
/// 生成された <c>GeneratedEditorPreviewBridge</c> に対する型安全な契約。
/// <c>EditorPreview.Host</c> は文字列リフレクションの代わりに、このインターフェースを 1 回のファクトリ呼び出しで取得して直接操作する。
/// </summary>
public interface IRuntimePreviewBridge:IDisposable {
    string SelectedLogicalSpatialProfile { get; }
    bool HasRuntimeView { get; }

    object ParseRuntimeLogicalScalar(string Text);
    bool InitializeRuntimeView(string?SceneName,string ContentDirectory,nint Surface,int Width,int Height,bool UseWarp);
    bool RenderRuntimeView(float PositionR,float PositionU,float PositionF,float RotationR,float RotationU,float RotationF,float RotationW,float FovYRadians,float NearZ,float FarZ);
    void ResizeRuntimeView(int Width,int Height);
    void SetRuntimeViewEffects(int Effects);
    void SetRuntimeViewImage(nint Destination,long Capacity);
    int TakeRuntimeViewImageAge();
    void SetRuntimeViewSelection(int[]NodeIndices);
    void SetRuntimeViewOverlay(float[]Triangles,float[]Lines);
    int RuntimeViewNodeCount();
    bool TrySetRuntimeViewComponent(int NodeIndex,object Value);
    byte[]?CaptureRuntimeViewPixels();
    void ShutdownRuntimeView();

    bool InitializeEditorWorld(string?SceneName);
    Guid EditorSpatialWorldId();
    void TickEditorWorldOnChange();
    void TickEditorWorldRealtime();
    void ShutdownEditorWorld();
}
