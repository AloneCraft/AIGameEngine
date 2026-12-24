namespace CSharpGameEngine.Content.Models;
public static class ModelRuntimeCodecs {
    public static IEnumerable<IRuntimeAssetCodec>Create()=>[
        Codec(ContentArtifactKind.Model,ModelArtifactCodec.ReadModel),
        Codec(ContentArtifactKind.Mesh,ModelArtifactCodec.ReadMesh),
        Codec(ContentArtifactKind.Skeleton,ModelArtifactCodec.ReadSkeleton),
        Codec(ContentArtifactKind.AnimationClip,ModelArtifactCodec.ReadClip),
        Codec(ContentArtifactKind.License,ModelArtifactCodec.ReadLicense)
    ];
    /// <summary>読み込んだ結果。どれも書き換えられない型なので、検査済みの同じ素材（<see cref="VerifiedEnvelopes"/>）を開き直すときは使い回す。</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ContentArtifact,object>Decoded=[];
    private delegate T PayloadReader<T>(ReadOnlySpan<byte>Payload);
    private static RuntimeAssetCodec<T>Codec<T>(ContentArtifactKind Kind,PayloadReader<T>Read) where T:notnull=>new(K=>K==Kind,(Artifact,Stop)=>{
        Stop.ThrowIfCancellationRequested();
        return ValueTask.FromResult((T)Decoded.GetValue(Artifact,Found=>Read(Found.Payload.AsSpan())));
    });
}
