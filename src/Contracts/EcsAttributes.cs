namespace CSharpGameEngine.Contracts;

/// <summary>
/// 外部クラスライブラリ（ランタイム・プラグイン等）に含まれる <c>ISystem</c>・<c>IRuntimeComponent&lt;T&gt;</c>・
/// <see cref="EcsRegisteredComponentAttribute"/> を Source Generator による自動検出対象として公開するマーカー属性。
/// </summary>
[AttributeUsage(AttributeTargets.Assembly,AllowMultiple=false)]
public sealed class EcsSystemAssemblyAttribute:Attribute {
}

/// <summary>
/// シーンや <c>Update</c>/<c>Spawn</c> に直接出現しない場合でも、生成される <c>World</c> の
/// <c>TryGetComponent</c>/<c>TrySetComponent</c> および <c>EcsComponentType</c> に登録するコンポーネント型を宣言する。
/// </summary>
[AttributeUsage(AttributeTargets.Struct|AttributeTargets.Assembly,AllowMultiple=true,Inherited=false)]
public sealed class EcsRegisteredComponentAttribute:Attribute {
    public EcsRegisteredComponentAttribute(){}
    public EcsRegisteredComponentAttribute(Type ComponentType){
        this.ComponentType=ComponentType??throw new ArgumentNullException(nameof(ComponentType));
    }
    public Type?ComponentType { get; }
}
