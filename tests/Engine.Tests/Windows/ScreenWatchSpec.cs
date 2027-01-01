using AIGameEngine.Runtime.Windows;
using Xunit;
namespace ScreenWatchTests;
public sealed class ScreenWatchSpec{
    [Fact,Trait("Category","Unit")]public void Advance(){
        const float Frame=1f/60f;
        static InvalidOperationException Stops(bool HasWindow)=>Assert.Throws<InvalidOperationException>(()=>{
            var Watch=new ScreenWatch();
            for(var Index=0;Index<1000;Index++){Watch.Advance(Frame,HasWindow,false);}
        });
        {
            //ウィンドウが無いときと、描く物が無いときで、足りない部品を知らせる
            Assert.Contains("no entity has an AppHost",Stops(false).Message);
            Assert.Contains("has no Level",Stops(true).Message);
        }
        {
            //画面が出ていれば、止めない
            var Watch=new ScreenWatch();
            for(var Index=0;Index<1000;Index++){Watch.Advance(Frame,true,true);}
        }
        {
            //読み込みで長くかかったフレームがあっても、すぐには止めない
            var Watch=new ScreenWatch();
            for(var Index=0;Index<10;Index++){Watch.Advance(60,false,false);}
        }
        {
            //途中で画面が出たら、待ち時間を数え直す
            var Watch=new ScreenWatch();
            for(var Round=0;Round<3;Round++){
                for(var Index=0;Index<200;Index++){Watch.Advance(Frame,false,false);}
                Watch.Advance(Frame,true,true);
            }
        }
    }
}
