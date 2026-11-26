# Third-party notices

## Unreal Engine content

The following attribution describes the source library referenced by this AIGameEngine game. The editor stores its location in machine-local settings.

`Assets/` contains content exported from Unreal Engine 5.8, from the Vehicle template (`TP_VehicleAdvBP`). This includes the sports car meshes (SM_SportsCar, SM_SportsCar_Glass, SM_SportsCar_Wheel) and the level meshes. The content is © Epic Games, Inc. and is licensed under the Unreal Engine End User License Agreement (https://www.unrealengine.com/eula). Its use and redistribution are subject to that agreement.

The C# Game Engine project bundles this content unchanged, at its owner's decision, with one addition: SM_SportsCar.glb carries an emissive texture made from the red channel of the template's T_SportsCar_Lights_M (the tail lights, for the brake lights; tools/UnrealExport/add_brake_light_emission.py). The vehicle values in Assets/Vehicles/SportsCar/SportsCarSetup.cgeasset are the template's vehicle movement settings converted to SI units. Anyone who uses or redistributes it is responsible for complying with the agreement.

## Engine package dependencies

A game restores these libraries through the AIGameEngine.Sdk package:
- SharpGLTF.Core (MIT)
- TerraFX.Interop.Windows (MIT)
- AssimpNet (MIT), including the Open Asset Import Library (BSD-3-Clause)

The engine's shader compiler carries Microsoft DirectX Shader Compiler binaries (University of Illinois/NCSA Open Source License and the Microsoft DirectX Shader Compiler license).
