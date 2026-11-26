using Uno.UI.Composition.Skia;
using Uno.UI.Composition.WebGpu;
using Uno.UI.Hosting;

namespace AIGameEngine.Studio;

internal static class Program{
    private static Task Main()=>UnoPlatformHostBuilder.Create()
        .App(()=>new App())
        .FontProvider(new BrowserFontProvider(SkiaBackend.CreateFontProvider()))
        .GraphicsBackend(WebGpuBackend.CreateGraphicsProvider())
        .GraphicsBackend(SkiaBackend.CreateGraphicsProvider())
        .UseWebAssembly().Build().RunAsync();
}
