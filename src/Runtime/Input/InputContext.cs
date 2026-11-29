using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Windows;

namespace CSharpGameEngine.Components.Input {
    /// <summary>Entity が有効な間、指定した入力マップの状態を上書きする。</summary>
    public struct InputContext {
        /// <summary><c>InputActions</c> を宣言した構造体の完全修飾名。</summary>
        public string? Name;
        public bool Active;
    }
}

namespace CSharpGameEngine.Runtime.Input {
    [SystemPhase(SystemPhase.FrameInput)]
    [RunsBefore(typeof(Window))]
    internal struct ApplyWorldInputContexts:ISystem {
        public void Update(in Components.Input.InputContext Context,EngineHost Host){
            if(!string.IsNullOrWhiteSpace(Context.Name)){
                Host.Input.StageWorldContext(Context.Name,Context.Active);
            }
        }
    }
}
