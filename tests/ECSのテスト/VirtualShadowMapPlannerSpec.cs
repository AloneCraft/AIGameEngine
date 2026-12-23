using System.Numerics;
using CSharpGameEngine.Rendering;
using Target=CSharpGameEngine.Rendering.VirtualShadowMapPlanner;
namespace CSharpGameEngine.Entities.Tests;
public sealed class VirtualShadowMapPlannerSpec {
    private static readonly Vector3 Light=Vector3.Normalize(new(0.3f,1f,0.6f));
    private static VirtualShadowBounds Box(int Id,Vector3 Center,float Half=0.5f)=>new(Id,Center-new Vector3(Half),Center+new Vector3(Half),true,true);
    private static VirtualShadowPageKey[]Around(Vector3 Center)=>[..from Level in Enumerable.Range(4,3) from X in Enumerable.Range(-2,5) from Y in Enumerable.Range(-2,5)
        let Page=Target.PageOf(Level,Center,default,Light) select Page with { X=Page.X+X,Y=Page.Y+Y }];
    /// <summary>0 でない場所の一覧が、表の中身と合うか。</summary>
    private static void CheckEntries(Target Planner){
        var Table=Planner.PageTable.ToArray();
        Assert.Equal(Enumerable.Range(0,Table.Length).Where(Index=>Table[Index]!=0),Planner.PageTableEntries.ToArray().Order());
        Assert.Equal(Planner.Statistics.Reused+Planner.PagesToRender.Count,Planner.PageTableEntries.Length);
    }
    [Fact,Trait("Category","Unit")]public void Plan(){
        {
            // 初めは全部を粗い段から作り、次のフレームは作らずに使う。同じ要求の重複は 1 つに数える。
            var Planner=new Target();
            VirtualShadowBounds[]Objects=[Box(1,Vector3.Zero),Box(2,new(40f,0f,0f))];
            var Requests=Around(Vector3.Zero);
            Planner.Plan(default,Vector3.Zero,Light,Objects,[..Requests,..Requests],1024);
            var Count=Planner.PagesToRender.Count;
            Assert.True(Count>=Requests.Length);
            Assert.Equal(Planner.PagesToRender.Select(static Page=>Page.Key.Level).OrderDescending(),Planner.PagesToRender.Select(static Page=>Page.Key.Level));
            CheckEntries(Planner);
            Planner.Plan(default,Vector3.Zero,Light,Objects,Requests,1024);
            Assert.Empty(Planner.PagesToRender);
            Assert.Equal(Count,Planner.Statistics.Reused);
            CheckEntries(Planner);
            // 動いた物、消えた物、現れた物、影を落とさなくなった物の下だけを作り直す。
            Objects[0]=Box(1,new(0.3f,0f,0f));
            Planner.Plan(default,Vector3.Zero,Light,Objects,Requests,1024);
            Assert.InRange(Planner.PagesToRender.Count,1,Count-1);
            CheckEntries(Planner);
            Planner.Plan(default,Vector3.Zero,Light,Objects.AsSpan(1),Requests,1024);
            Assert.InRange(Planner.PagesToRender.Count,1,Count-1);
            Planner.Plan(default,Vector3.Zero,Light,Objects,Requests,1024);
            Assert.InRange(Planner.PagesToRender.Count,1,Count-1);
            Objects[0]=Objects[0] with { CastsShadow=false };
            Planner.Plan(default,Vector3.Zero,Light,Objects,Requests,1024);
            Assert.InRange(Planner.PagesToRender.Count,1,Count-1);
            Planner.Plan(default,Vector3.Zero,Light,Objects,Requests,1024);
            Assert.Empty(Planner.PagesToRender);
        }
        {
            // カメラが動いて窓がずれても、前の場所の値は残らない。要求がなければ表は空。
            var Planner=new Target();
            VirtualShadowBounds[]Objects=[Box(1,Vector3.Zero)];
            for(var Step=0;Step<20;Step++){
                var Camera=new Vector3(Step*1.7f,0f,Step*0.4f);
                Planner.Plan(default,Camera,Light,Objects,Around(Camera),256);
                CheckEntries(Planner);
            }
            Planner.Plan(default,Vector3.Zero,Light,Objects,[],256);
            Assert.Empty(Planner.PageTableEntries.ToArray());
            CheckEntries(Planner);
        }
    }
}
