using System;
using AIGameEngine.Entities;
namespace AIGameEngine.Tests;
using AIGameEngine.Entities;
public sealed class SceneComponentIconAttribute{
    [Fact,Trait("Category","Unit")]public void Constructor_StoresTheProjectRelativePath(){
        Entities.SceneComponentIconAttribute IconAttribute=new("Assets/Icons/component.svg");
        Assert.Equal("Assets/Icons/component.svg",IconAttribute.ProjectRelativePath);
    }
    [Fact,Trait("Category","Unit")]public void Usage_IsRestrictedToOneStructAttribute(){
        var Usage=Assert.IsType<AttributeUsageAttribute>(
                                                         System.Attribute.GetCustomAttribute(typeof(Entities.SceneComponentIconAttribute),typeof(AttributeUsageAttribute)));
        Assert.Equal(AttributeTargets.Struct,Usage.ValidOn);
        Assert.False(Usage.AllowMultiple);
        Assert.False(Usage.Inherited);
    }
}
