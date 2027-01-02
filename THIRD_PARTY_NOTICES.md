# Third-party notices

## Unreal Engine template reference material

AIGameEngine resolves each template's models, animation, sound and level data from a user-selected local asset library. The notices in Templates/ThirdPerson, FirstPerson, TopDown and Vehicle identify the original sources and terms for those assets. Cooked game outputs may include assets derived from the selected library.

## Fonts

`assets/Fonts/Roboto-Regular.cgefont` and `Roboto-Light.cgefont` (shipped in the AIGameEngine.Sdk package and copied into every game's `Fonts/`) are the Roboto Regular and Light typefaces baked to signed distance field atlases by `Cge font` (tools/SdkTool), from the font files that Unreal Engine 5.8 ships (`Engine/Content/Slate/Fonts`). Roboto is © Google and is licensed under the Apache License, Version 2.0; the license text is `assets/Fonts/ROBOTO_LICENSE.txt` and travels with the SDK package.

Studio's browser package includes [Noto Sans JP](https://github.com/google/fonts/tree/main/ofl/notosansjp) for Japanese glyphs. The font is © 2014–2021 Adobe and is distributed under the SIL Open Font License 1.1. The license accompanies the font under `Studio.Desktop/Assets/Fonts`.

## Engine package dependencies

A game restores these libraries through the AIGameEngine.Sdk package:
- StbImageSharp 2.30.16 (Unlicense OR MIT), managed PNG/JPEG decoding in the L7 import tools and in Android and browser games. Package project: https://github.com/StbSharp/StbImageSharp
- SharpGLTF.Core (MIT)
- TerraFX.Interop.Windows (MIT)
- AssimpNet (MIT), including the Open Asset Import Library (BSD-3-Clause)

The engine's shader compiler carries Microsoft DirectX Shader Compiler binaries (University of Illinois/NCSA Open Source License and the Microsoft DirectX Shader Compiler license).
