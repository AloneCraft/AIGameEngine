using System.Reflection;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Windows;
namespace MaterialProgramProbe;
/// <summary>
/// 材質や画像をレンダラーへ渡す処理が、どれも絵を出す処理より前に決まっているかを、始めに 1 度だけ確かめる。
/// 決まりを書き忘れた処理の順番は、ゲームの中身によってたまたま変わる。
/// </summary>
internal struct OrderProbe:ISystem {
    private bool Checked;
    public void Update(in Camera Camera,ref State State){
        if(this.Checked){ return; }
        this.Checked=true;
        var Kinds=typeof(Present).Assembly.GetTypes().Where(static Kind=>Kind.GetCustomAttribute<SystemPhaseAttribute>()?.Phase==SystemPhase.Presentation).ToArray();
        var Later=Kinds.ToDictionary(static Kind=>Kind,static Kind=>Kind.GetCustomAttributes<RunsBeforeAttribute>().Select(static Order=>Order.SystemType).ToHashSet());
        foreach(var Kind in Kinds){
            foreach(var Order in Kind.GetCustomAttributes<RunsAfterAttribute>()){
                if(Later.TryGetValue(Order.SystemType,out var Followers)){ Followers.Add(Kind); }
            }
        }
        var Drawing=Kinds.Where(static Kind=>Kind.GetMethods().Any(static Method=>Method.Name=="Update"&&Method.GetParameters().Any(static Part=>Part.ParameterType==typeof(SurfaceTextures)))).ToArray();
        var Loose=Drawing.Where(Kind=>!Reaches(Kind,[])).Select(static Kind=>Kind.Name).ToArray();
        if(Drawing.Length==0||Loose.Length>0){ throw new InvalidOperationException("絵を出す前に終わると決まっていない処理："+string.Join('、',Loose)); }
        bool Reaches(Type Kind,HashSet<Type>Seen)=>Kind==typeof(Present)||Seen.Add(Kind)&&Later.TryGetValue(Kind,out var Next)&&Next.Any(After=>Reaches(After,Seen));
    }
}
