namespace AIGameEngine.Entities;

/// <summary>
/// <c>World</c>上のSceneインスタンスへの軽量ハンドル(ADR-0040)。同じScene定義を何度でも
/// instantiateでき、それぞれ独立した<see cref="SceneInstance"/>になる。
///
/// <para>
/// <see cref="Entity"/>と同様に世代(<see cref="Version"/>)を持つ。Sceneスロットを再利用しても、
/// 古いハンドルが新しいSceneを指すABA問題を防ぐ。
/// </para>
/// </summary>
/// <name ja="シーンインスタンス" en="Scene instance" es="Instancia de escena" zh="场景实例" ko="씬 인스턴스"/>
/// <name of="Slot" ja="スロット" en="Slot" es="Ranura" zh="槽位" ko="슬롯"/>
/// <name of="Version" ja="世代" en="Version" es="Versión" zh="版本" ko="버전"/>
public readonly record struct SceneInstance(int Slot,int Version){
    /// <summary>どのSceneにも属さないことを表す。<c>default(SceneInstance)</c>も同様に無効(世代は1から始まる)。</summary>
    public static SceneInstance None=>new(-1,0);

    public bool IsNone=>this.Slot<0;
}
