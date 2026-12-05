using System;
using AIGameEngine.Entities;
namespace AIGameEngine.Entities.Tests;
public sealed class SceneComponentIconAttributeTests{
    [Fact,Trait("Category","Unit")]public void Constructor_StoresTheProjectRelativePath(){
        SceneComponentIconAttribute IconAttribute=new("Assets/Icons/component.svg");
        Assert.Equal("Assets/Icons/component.svg",IconAttribute.ProjectRelativePath);
    }
    [Fact,Trait("Category","Unit")]public void Usage_IsRestrictedToOneStructAttribute(){
        var Usage=Assert.IsType<AttributeUsageAttribute>(
                                                         System.Attribute.GetCustomAttribute(typeof(SceneComponentIconAttribute),typeof(AttributeUsageAttribute)));
        Assert.Equal(AttributeTargets.Struct,Usage.ValidOn);
        Assert.False(Usage.AllowMultiple);
        Assert.False(Usage.Inherited);
    }
}
