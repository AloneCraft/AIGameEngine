using System.Text.Json;
using Connection=AIGameEngine.Authoring.StudioConnection;
using Target=AIGameEngine.Authoring.SceneEditing;
namespace AIGameEngine.Tests;
using AIGameEngine.Authoring;
public sealed class StudioConnection{
    [Fact,Trait("Category","Integration")]public async Task SendAsync(){
        var Project=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        using var Lifetime=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var Server=Connection.ListenAsync(Project,(Request,_)=>{
            var Revision=Request.Revision!;
            if(Request.Edits is{}Edits){Revision=Edits[0].Value.GetRawText();}
            return Task.FromResult(new StudioResponse(new("Scenes/World.json",Revision,null,[],null),null));
        },Lifetime.Token);
        try{
            var Request=new StudioRequest("inspect","live-revision");
            var Reply=await Connection.SendAsync(Project,Request,3000,Lifetime.Token);
            Assert.Null(Reply.Error);
            Assert.Equal("live-revision",Reply.Scene?.Revision);
            var Edit=new StudioRequest("apply","live-revision",[
                new("set_member",Id:"hero",Component:"Health",Member:"Target"){Value=JsonSerializer.SerializeToElement<object?>(null)}
            ]);
            var Updated=await Connection.SendAsync(Project,Edit,3000,Lifetime.Token);
            Assert.Null(Updated.Error);
            Assert.Equal("null",Updated.Scene?.Revision);
        }finally{
            await Lifetime.CancelAsync();
            await Server;
        }
    }
    [Fact,Trait("Category","Unit")]public void ApplyBatch(){
        const string Child="e5634005-b191-49ca-8e9f-1c4f6b41665a";
        const string Copy="54207f40-a7fe-457f-9321-9ef834d90cac";
        var Original=new Document("Scenes/World.json","""{"root":{"id":"root","name":"World"}}""","r1");
        var Before=Connection.Revision(Original);
        var Applied=Original with{Text=Target.ApplyBatch(Original,[
            new("create",Id:Child,Name:"Enemy"),
            new("add_component",Id:Child,Component:"Health"),
            new("set_member",Id:Child,Component:"Health",Member:"Hp"){Value=JsonSerializer.SerializeToElement(80)},
            new("duplicate",Id:Child,NewId:Copy),
            new("reparent",Id:Copy,Parent:Child)
        ])};
        Assert.NotEqual(Before,Connection.Revision(Applied));
        Assert.Equal(Child,Target.Outline(Applied).Single(Node=>Node.Id==Copy).Parent);
        Assert.Equal(80,(int?)Target.Inspect(Applied,Copy)["components"]![0]!["members"]!["Hp"]);
        Assert.Throws<InvalidDataException>(()=>Target.ApplyBatch(Applied,[
            new("remove_component",Id:Child,Component:"Health"),
            new("reparent",Id:Child,Parent:Copy)
        ]));
        Assert.Equal(80,(int?)Target.Inspect(Applied,Child)["components"]![0]!["members"]!["Hp"]);
        var Removed=Applied with{Text=Target.ApplyBatch(Applied,[new("delete",Id:Child)])};
        Assert.Single(Target.Outline(Removed));
    }
}
