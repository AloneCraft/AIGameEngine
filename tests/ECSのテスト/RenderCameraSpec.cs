using System.Numerics;
using CSharpGameEngine.Rendering.View;

namespace CSharpGameEngine.Entities.Tests;

public class RenderCameraSpec {
    [Fact]public void TrySetWorldOrientation(){
        var Fresh=RenderCamera.CreateFirstPerson(new Vector3(1,2,3));
        {
            //回転のない向きを書いても、作ったままのカメラと 1 ビットも変わらない
            var Camera=Fresh;
            Assert.True(Camera.TrySetWorldOrientation(Vector3.UnitZ,Vector3.UnitY));
            Assert.Equal(Fresh.GetView(),Camera.GetView());
        }
        {
            //回した後に回転のない向きを書くと、元へ戻る
            var Camera=Fresh;
            Assert.True(Camera.TrySetWorldOrientation(Vector3.UnitX,Vector3.UnitY));
            Assert.NotEqual(Fresh.GetView(),Camera.GetView());
            Assert.True(Camera.TrySetWorldOrientation(Vector3.UnitZ,Vector3.UnitY));
            Assert.Equal(Fresh.GetView(),Camera.GetView());
        }
        {
            //潰れた向きは断り、前の向きを保つ
            var Camera=Fresh;
            Assert.False(Camera.TrySetWorldOrientation(Vector3.Zero,Vector3.UnitY));
            Assert.Equal(Fresh.GetView(),Camera.GetView());
        }
    }
}
