using AIGameEngine.Studio;

namespace AIGameEngine.Tests.Authoring;

public sealed class GraphViewTests{
    [Fact,Trait("Category","Unit")]public void Fit(){
        var View=new GraphView();
        {
            //図の全体が、中央に入る
            View.Fit(200,100,400,400);
            Assert.Equal((2f,0f,100f),(View.Zoom,View.X,View.Y));
        }
        {
            //利用者が動かした後は、合わせ直さない。戻すと合わせる
            View.Pan(5,0);
            View.Fit(200,100,800,800);
            Assert.Equal(5f,View.X);
            View.Reset();
            View.Fit(200,100,800,800);
            Assert.Equal(4f,View.Zoom);
        }
    }

    [Fact,Trait("Category","Unit")]public void ZoomAt(){
        var View=new GraphView();
        {
            //ポインターの下の図の点は、動かない
            View.ZoomAt(100,50,2);
            Assert.Equal(100f,(100-0)/1f*View.Zoom+View.X,3);
            Assert.Equal(50f,50*View.Zoom+View.Y,3);
        }
        {
            //倍率は上下の限りで止まる
            View.ZoomAt(0,0,100);
            Assert.Equal(GraphView.Most,View.Zoom);
            View.ZoomAt(0,0,-100);
            Assert.Equal(GraphView.Least,View.Zoom);
        }
    }
}
