namespace CSharpGameEngine.Effects;

/// <summary>32 ビットの語の置き場。GPU では、引数の名前（<c>Data</c>、<c>Cells</c>、<c>Drawn</c>、<c>Given</c>、<c>Args</c>）が、どの置き場かを決める。</summary>
internal readonly struct EffectWords(uint[]Items) {
    private readonly uint[]Items=Items;
    public uint this[uint At] { get=>this.Items[At]; set=>this.Items[At]=value; }
}
