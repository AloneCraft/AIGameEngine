import { dotnet } from "./_framework/dotnet.js";

const canvas = document.querySelector("canvas");
const status = document.querySelector("output");
const headerSize=29, drawStride=55, uniformFloats=68;
const drawFlagsOffset=48, meshRevisionOffset=49, skinSourceOffset=50, surfaceOffset=51, emissiveOffset=52;
const castsShadow=1,hiddenFromCamera=2;
const roughnessOffset=40, metallicOffset=44, materialUniformOffset=60, emissiveUniformOffset=64;
// 変形前の頂点 1 つの float の数（PortableScene.CreateSkinSource）。位置、法線、関節 8、重み 8、接線 4。
const skinRestFloats=26;
const virtualUniformFloats=92, shadowUniformBytes=128, virtualPageHeader=19;
const skyViewWorkgroups=48;
const dot=(a,b)=>a[0]*b[0]+a[1]*b[1]+a[2]*b[2];
const cross=(a,b)=>[a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0]];
function meshBounds(data) {
    const vertices=new Float32Array(data.buffer,data.byteOffset,data.byteLength/4);
    const min=[Infinity,Infinity,Infinity],max=[-Infinity,-Infinity,-Infinity];
    for(let i=0;i<vertices.length;i+=6) {
        for(let axis=0;axis<3;axis++){
            min[axis]=Math.min(min[axis],vertices[i+axis]);
            max[axis]=Math.max(max[axis],vertices[i+axis]);
        }
    }
    return {center:min.map((value,i)=>(value+max[i])*.5),extent:min.map((value,i)=>(max[i]-value)*.5)};
}
function projectShadow(frame,meshes,uniforms) {
    uniforms[16]=-1;
    if(!(frame[10]>=0) || frame.length<=headerSize) return false;
    const forward=[-frame[3],-frame[4],-frame[5]];
    const worldUp=frame.subarray(11,14);
    const seed=Math.abs(dot(worldUp,forward))<.95 ? worldUp : frame.subarray(14,17);
    const perpendicular=cross(seed,forward);
    const length=Math.hypot(...perpendicular);
    const right=perpendicular.map(value=>value/length);
    const axes=[right,cross(forward,right),forward];
    const low=[Infinity,Infinity,Infinity],high=[-Infinity,-Infinity,-Infinity];
    let hasCaster=false;
    for(let i=headerSize;i<frame.length;i+=drawStride){
        const {center,extent}=meshes.get(frame[i]).bounds;
        const pose=frame.subarray(i+1,i+17);
        hasCaster||=(frame[i+drawFlagsOffset]&castsShadow)!==0;
        for(let axis=0;axis<3;axis++){
            const direction=axes[axis];
            const x=dot(pose.subarray(0,3),direction);
            const y=dot(pose.subarray(4,7),direction);
            const z=dot(pose.subarray(8,11),direction);
            const middle=dot(pose.subarray(12,15),direction)+center[0]*x+center[1]*y+center[2]*z;
            const radius=extent[0]*Math.abs(x)+extent[1]*Math.abs(y)+extent[2]*Math.abs(z);
            low[axis]=Math.min(low[axis],middle-radius);
            high[axis]=Math.max(high[axis],middle+radius);
        }
    }
    if(!hasCaster) return false;
    // シャドウマップの端でもフィルターが参照できるように余白を足す。
    for(let axis=0;axis<3;axis++){
        const span=high[axis]-low[axis]+2;
        const scale=(axis===2?1:2)/span;
        for(let component=0;component<3;component++) uniforms[component*4+axis]=axes[axis][component]*scale;
        uniforms[12+axis]=axis===2?(1-low[axis])*scale:-(low[axis]+high[axis])/span;
    }
    uniforms[15]=1;
    uniforms[16]=frame[10]/(high[2]-low[2]+2);
    return true;
}
async function initializeRuntime() {
    const runtime=await dotnet.create();
    return (await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName)).AIGameEngine.Runtime.Browser.BrowserGame;
}
async function preparePipelines() {
    const loadShader=async path=>{
        const response=await fetch(path);
        if(!response.ok) throw new Error(`${path}: HTTP ${response.status}`);
        return response.text();
    };
    const [adapter,code,skinCode,cloudCode]=await Promise.all([navigator.gpu?.requestAdapter(),
        loadShader("./scene.wgsl"),loadShader("./skinning.wgsl"),loadShader("./volumetric-cloud.wgsl")]);
    if (!adapter) throw new Error("このブラウザーでは WebGPU アダプターを利用できません。HTTPS または localhost で開いてください。");
    const device = await adapter.requestDevice();
    const format = navigator.gpu.getPreferredCanvasFormat();
    const module = device.createShaderModule({code:code+"\n"+cloudCode});
    const skinTask=device.createComputePipelineAsync({layout:"auto",
        compute:{module:device.createShaderModule({code:skinCode}),entryPoint:"deform"}});
    const objectLayout=device.createBindGroupLayout({entries:[{binding:0,visibility:GPUShaderStage.VERTEX|GPUShaderStage.FRAGMENT,buffer:{}}]});
    const shadowUniform={binding:0,visibility:GPUShaderStage.VERTEX|GPUShaderStage.FRAGMENT,buffer:{}};
    const shadowWriteLayout=device.createBindGroupLayout({entries:[{
        ...shadowUniform,buffer:{hasDynamicOffset:true,minBindingSize:shadowUniformBytes}
    }]});
    const shadowReadLayout=device.createBindGroupLayout({entries:[
        shadowUniform,{binding:1,visibility:GPUShaderStage.FRAGMENT,texture:{sampleType:"depth"}},
        {binding:2,visibility:GPUShaderStage.FRAGMENT,sampler:{type:"comparison"}},
        {binding:3,visibility:GPUShaderStage.VERTEX|GPUShaderStage.FRAGMENT,buffer:{}},
        {binding:4,visibility:GPUShaderStage.FRAGMENT,texture:{sampleType:"depth"}},
        {binding:5,visibility:GPUShaderStage.FRAGMENT,buffer:{type:"read-only-storage"}},
        {binding:6,visibility:GPUShaderStage.FRAGMENT,texture:{sampleType:"depth"}},
    ]});
    const occlusionLayout=device.createBindGroupLayout({entries:[
        {binding:0,visibility:GPUShaderStage.FRAGMENT,texture:{sampleType:"depth"}},
        {binding:1,visibility:GPUShaderStage.FRAGMENT,buffer:{type:"uniform"}},
        {binding:2,visibility:GPUShaderStage.FRAGMENT,buffer:{type:"uniform"}},
        {binding:3,visibility:GPUShaderStage.FRAGMENT,buffer:{type:"read-only-storage"}},
        {binding:4,visibility:GPUShaderStage.FRAGMENT,buffer:{type:"read-only-storage"}},
        {binding:5,visibility:GPUShaderStage.FRAGMENT,buffer:{type:"read-only-storage"}},
    ]});
    const surfaceLayout=device.createBindGroupLayout({entries:[
        {binding:0,visibility:GPUShaderStage.VERTEX|GPUShaderStage.FRAGMENT,buffer:{type:"read-only-storage"}},
        {binding:1,visibility:GPUShaderStage.VERTEX,buffer:{type:"read-only-storage"}},
        ...[2,3,4,5].map(binding=>({binding,visibility:GPUShaderStage.FRAGMENT,texture:{sampleType:"float"}})),
        {binding:6,visibility:GPUShaderStage.FRAGMENT,sampler:{type:"filtering"}},
    ]});
    const geometryTask = device.createRenderPipelineAsync({
        layout:device.createPipelineLayout({bindGroupLayouts:[objectLayout,shadowReadLayout,occlusionLayout,surfaceLayout]}),
        vertex:{module,entryPoint:"vertex",buffers:[{arrayStride:24,attributes:[
            {shaderLocation:0,format:"float32x3",offset:0},{shaderLocation:1,format:"float32x3",offset:12}]}]},
        fragment:{module,entryPoint:"fragment",targets:[{format:"rgba16float"}]},
        primitive:{topology:"triangle-list"},depthStencil:{format:"depth24plus",depthCompare:"less",depthWriteEnabled:true}
    });
    const receiverTask=device.createRenderPipelineAsync({
        layout:device.createPipelineLayout({bindGroupLayouts:[objectLayout]}),
        vertex:{module,entryPoint:"receiver_vertex",buffers:[{arrayStride:24,attributes:[{shaderLocation:0,format:"float32x3",offset:0}]}]},
        fragment:{module,entryPoint:"receiver_fragment",targets:[]},
        primitive:{topology:"triangle-list"},depthStencil:{format:"depth24plus",depthCompare:"less",depthWriteEnabled:true},
    });
    const shadowTask=device.createRenderPipelineAsync({
        layout:device.createPipelineLayout({bindGroupLayouts:[objectLayout,shadowWriteLayout]}),
        vertex:{module,entryPoint:"shadow_vertex",buffers:[{arrayStride:24,attributes:[{shaderLocation:0,format:"float32x3",offset:0}]}]},
        fragment:{module,entryPoint:"shadow_fragment",targets:[]},
        primitive:{topology:"triangle-list"},depthStencil:{format:"depth24plus",depthCompare:"less",depthWriteEnabled:true},
    });
    const clearTask=device.createRenderPipelineAsync({
        layout:"auto",vertex:{module,entryPoint:"screen"},
        depthStencil:{format:"depth24plus",depthCompare:"always",depthWriteEnabled:true}
    });
    const presentTask = device.createRenderPipelineAsync({layout:"auto",vertex:{module,entryPoint:"screen"},
        fragment:{module,entryPoint:"display",targets:[{format}]},primitive:{topology:"triangle-list"}});
    const exposureTask=Promise.all(["meterExposure","adaptExposure"].map(entryPoint=>
        device.createComputePipelineAsync({layout:"auto",compute:{module,entryPoint}})));
    const skyTask=device.createRenderPipelineAsync({layout:"auto",vertex:{module,entryPoint:"screen"},
        fragment:{module,entryPoint:"sky",targets:[{format:"rgba16float"}]},primitive:{topology:"triangle-list"},
        depthStencil:{format:"depth24plus",depthCompare:"always",depthWriteEnabled:false}});
    const bakeTask=Promise.all(["bakeSkyMultiple","bakeSkyViewAndAmbient"].map(entryPoint=>
        device.createComputePipelineAsync({layout:"auto",compute:{module,entryPoint}})));
    const [geometry,receiverPipeline,shadowPipeline,clearTile,present,skyPipeline,
        [meterPipeline,adaptPipeline],[skyMultiplePipeline,skyBakePipeline],skinPipeline]=await Promise.all([
        geometryTask,receiverTask,shadowTask,clearTask,presentTask,skyTask,exposureTask,bakeTask,skinTask
    ]);
    return {device,format,objectLayout,shadowReadLayout,shadowWriteLayout,occlusionLayout,surfaceLayout,
        geometry,receiverPipeline,shadowPipeline,clearTile,present,skyPipeline,meterPipeline,adaptPipeline,
        skyMultiplePipeline,skyBakePipeline,skinPipeline};
}
async function start() {
    const [gpu,api]=await Promise.all([preparePipelines(),initializeRuntime()]);
    const {device,format,objectLayout,shadowReadLayout,shadowWriteLayout,occlusionLayout,surfaceLayout,
        geometry,receiverPipeline,shadowPipeline,clearTile,present,skyPipeline,meterPipeline,adaptPipeline,
        skyMultiplePipeline,skyBakePipeline,skinPipeline}=gpu;
    const surface=canvas.getContext("webgpu");
    surface.configure({device,format,alphaMode:"opaque"});
    const occlusionBuffer=device.createBuffer({label:"aige-ambient-occlusion",size:16,
        usage:GPUBufferUsage.UNIFORM|GPUBufferUsage.COPY_DST});
    const occlusionData=new Float32Array(4);
    const fogBuffer=device.createBuffer({label:"aige-geometry-height-fog",size:32,usage:GPUBufferUsage.UNIFORM|GPUBufferUsage.COPY_DST});
    const fogData=new Float32Array(8);
    const noFogData=new Float32Array(8);
    const skyAmbient=device.createBuffer({label:"aige-sky-ambient",size:16,usage:GPUBufferUsage.STORAGE});
    const indirectBuffer=device.createBuffer({label:"aige-indirect-light",size:(8+4096*4)*16,
        usage:GPUBufferUsage.STORAGE|GPUBufferUsage.COPY_DST});
    const inactiveIndirect=new Float32Array(20);
    let indirectActive=false;
    let indirectRevision=-1;
    const inactiveSkyOcclusion=device.createBuffer({label:"aige-inactive-surface-sky",size:16,usage:GPUBufferUsage.STORAGE});
    let surfaceSkyOcclusion=inactiveSkyOcclusion;
    let surfaceSkyOcclusionRevision=0;
    const inactiveReceiver=device.createTexture({size:[1,1],format:"depth24plus",usage:GPUTextureUsage.TEXTURE_BINDING});
    function bindReceiver(view){
        return device.createBindGroup({layout:occlusionLayout,
            entries:[{binding:0,resource:view},{binding:1,resource:{buffer:occlusionBuffer}},
                {binding:2,resource:{buffer:fogBuffer}},{binding:3,resource:{buffer:skyAmbient}},
                {binding:4,resource:{buffer:indirectBuffer}},{binding:5,resource:{buffer:surfaceSkyOcclusion}}]});
    }
    const inactiveReceiverView=inactiveReceiver.createView();
    let inactiveOcclusion=bindReceiver(inactiveReceiverView);
    let receiverDepth,receiverView,occlusionGroup=inactiveOcclusion;
    const shadowSize=1024;
    const shadowTexture=device.createTexture({size:[shadowSize,shadowSize],format:"depth24plus",
        usage:GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING});
    const shadowView=shadowTexture.createView();
    const shadowBuffer=device.createBuffer({label:"aige-shadow-camera",size:shadowUniformBytes,usage:GPUBufferUsage.UNIFORM|GPUBufferUsage.COPY_DST});
    const atlasSize=api.ShadowAtlasSize(),tileSize=api.ShadowTileSize(),pageCapacity=api.ShadowPageCapacity();
    const stride=Math.ceil(shadowUniformBytes/device.limits.minUniformBufferOffsetAlignment)*device.limits.minUniformBufferOffsetAlignment;
    const virtualProjectionBuffer=device.createBuffer({label:"aige-virtual-shadow-projections",size:pageCapacity*stride,
        usage:GPUBufferUsage.UNIFORM|GPUBufferUsage.COPY_DST});
    const virtualMatrices=new Float32Array(pageCapacity*stride/4);
    const virtualTable=device.createBuffer({label:"aige-virtual-shadow-table",size:virtualUniformFloats*4,
        usage:GPUBufferUsage.UNIFORM|GPUBufferUsage.COPY_DST});
    const virtualOff=new Float32Array(virtualUniformFloats);
    virtualOff[16]=-1;
    virtualOff[22]=-1;
    const atlas=device.createTexture({label:"aige-virtual-shadow-atlas",size:[atlasSize,atlasSize],format:"depth24plus",
        usage:GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING});
    const atlasView=atlas.createView();
    let atlasInitialized=false;
    const shadowData=new Float32Array(shadowUniformBytes/4);
    const shadowEntry={binding:0,resource:{buffer:shadowBuffer}};
    const shadowWrite=device.createBindGroup({layout:shadowWriteLayout,entries:[{binding:0,resource:{buffer:shadowBuffer,size:shadowUniformBytes}}]});
    const virtualWrite=device.createBindGroup({layout:shadowWriteLayout,entries:[
        {binding:0,resource:{buffer:virtualProjectionBuffer,size:shadowUniformBytes}},
    ]});
    const comparison=device.createSampler({compare:"less-equal",minFilter:"linear",magFilter:"linear"});
    const localData=device.createBuffer({label:"aige-local-light-pages",size:api.LocalShadowBufferFloats()*4,
        usage:GPUBufferUsage.STORAGE|GPUBufferUsage.COPY_DST});
    let localAtlas,localView,localProjections,localMatrices,localWrite;
    const makeShadowRead=localView=>device.createBindGroup({layout:shadowReadLayout,entries:[
        shadowEntry,{binding:1,resource:shadowView},
        {binding:2,resource:comparison},
        {binding:3,resource:{buffer:virtualTable}},{binding:4,resource:atlasView},
        {binding:5,resource:{buffer:localData}},{binding:6,resource:localView},
    ]});
    let shadowRead=makeShadowRead(shadowView);
    const exposureBins=device.createBuffer({label:"aige-exposure-bins",size:64*2*4,usage:GPUBufferUsage.STORAGE|GPUBufferUsage.COPY_DST});
    const exposureState=device.createBuffer({label:"aige-exposure-state",size:16,usage:GPUBufferUsage.STORAGE|GPUBufferUsage.COPY_DST});
    const exposureParams=device.createBuffer({label:"aige-exposure-parameters",size:32,usage:GPUBufferUsage.UNIFORM|GPUBufferUsage.COPY_DST});
    const exposureData=new Float32Array(8);
    const neutralExposure=new Float32Array([0,1,0,0]);
    device.queue.writeBuffer(exposureState,0,neutralExposure);
    const binsEntry={binding:4,resource:{buffer:exposureBins}};
    const paramsEntry={binding:5,resource:{buffer:exposureParams}};
    const adaptGroup=device.createBindGroup({layout:adaptPipeline.getBindGroupLayout(0),
        entries:[binsEntry,paramsEntry,{binding:6,resource:{buffer:exposureState}}]});
    const environmentBuffer=device.createBuffer({label:"aige-environment",size:96,usage:GPUBufferUsage.UNIFORM|GPUBufferUsage.COPY_DST});
    const environmentEntry={binding:2,resource:{buffer:environmentBuffer}};
    const skySettings=device.createBuffer({label:"aige-sky-settings",size:52*4,usage:GPUBufferUsage.UNIFORM|GPUBufferUsage.COPY_DST});
    const skyMultiple=device.createBuffer({label:"aige-sky-multiple",size:33*16,usage:GPUBufferUsage.STORAGE});
    const skyView=device.createBuffer({label:"aige-sky-view",size:64*48*16,usage:GPUBufferUsage.STORAGE});
    const skySettingsEntry={binding:7,resource:{buffer:skySettings}};
    const skyMultipleEntry={binding:8,resource:{buffer:skyMultiple}};
    const skyMultipleGroup=device.createBindGroup({layout:skyMultiplePipeline.getBindGroupLayout(0),entries:[
        environmentEntry,skySettingsEntry,skyMultipleEntry]});
    const skyBakeGroup=device.createBindGroup({layout:skyBakePipeline.getBindGroupLayout(0),entries:[
        environmentEntry,skySettingsEntry,skyMultipleEntry,{binding:10,resource:{buffer:skyView}},
        {binding:12,resource:{buffer:skyAmbient}}]});
    const skyGroup=device.createBindGroup({layout:skyPipeline.getBindGroupLayout(0),entries:[
        environmentEntry,skySettingsEntry,{binding:11,resource:{buffer:skyView}},{binding:13,resource:{buffer:skyAmbient}}]});
    const environmentData=new Float32Array(24);
    let previousSkySettings,previousSunUp;
    function updateSky(encoder,settings,sunUp){
        if(!settings.length)return;
        const solarChanged=!previousSkySettings||Math.abs(sunUp-previousSunUp)>1e-5;
        const multipleChanged=solarChanged||settings.subarray(0,28).some((value,index)=>
            index!==2&&value!==previousSkySettings[index]);
        const viewChanged=multipleChanged||settings[2]!==previousSkySettings[2];
        if(!previousSkySettings||settings.some((value,index)=>value!==previousSkySettings[index])){
            device.queue.writeBuffer(skySettings,0,settings);
            previousSkySettings=new Float32Array(settings);
        }
        if(!viewChanged)return;
        if(multipleChanged){
            const multiple=encoder.beginComputePass({label:"aige-sky-multiple"});
            multiple.setPipeline(skyMultiplePipeline);
            multiple.setBindGroup(0,skyMultipleGroup);
            multiple.dispatchWorkgroups(5);
            multiple.end();
            previousSunUp=sunUp;
        }
        const view=encoder.beginComputePass({label:"aige-sky-view"});
        view.setPipeline(skyBakePipeline);
        view.setBindGroup(0,skyBakeGroup);
        view.dispatchWorkgroups(skyViewWorkgroups+(multipleChanged?1:0));
        view.end();
    }
    const meshes = new Map(), objects = [];
    // 面の素材（scene.wgsl の @group(3)）。画像は番号と色空間の組で 1 度だけ作り、元のモデルと切断した破片の描画で共有する。
    const surfaceTextures=new Map(), surfaceUvs=new Map(), surfaceTangents=new Map(), surfaceGroups=new Map(), surfaceViewSets=new Map();
    const surfaceSampler=device.createSampler({addressModeU:"repeat",addressModeV:"repeat",minFilter:"linear",magFilter:"linear"});
    // 画像を持たない描画の空の配列。scene.wgsl は UV の配列の長さが 1 以下なら素材を引かない。
    const emptyUvs=device.createBuffer({size:8,usage:GPUBufferUsage.STORAGE});
    const emptyTangents=device.createBuffer({size:16,usage:GPUBufferUsage.STORAGE});
    function uploadTexture(width,height,pixels,srgb){
        // 基本色と発光は sRGB として読み、標本を線形の値にする。法線と metallic・粗さはそのままの値として読む。
        const resource=device.createTexture({size:[width,height],format:srgb?"rgba8unorm-srgb":"rgba8unorm",
            usage:GPUTextureUsage.TEXTURE_BINDING|GPUTextureUsage.COPY_DST});
        device.queue.writeTexture({texture:resource},pixels,{bytesPerRow:width*4},[width,height]);
        return {resource,view:resource.createView()};
    }
    function createSurfaceGroup(uvBuffer,tangentBuffer,views){
        return device.createBindGroup({layout:surfaceLayout,entries:[
            {binding:0,resource:{buffer:uvBuffer}},{binding:1,resource:{buffer:tangentBuffer}},
            ...views.map((view,index)=>({binding:2+index,resource:view})),{binding:6,resource:surfaceSampler},
        ]});
    }
    const whiteTexture=uploadTexture(1,1,new Uint8Array([255,255,255,255]),false);
    const untexturedGroup=createSurfaceGroup(emptyUvs,emptyTangents,Array(4).fill(whiteTexture.view));
    function surfaceBuffer(cache,meshId,read,label){
        let buffer=cache.get(meshId);
        if(buffer)return buffer;
        const bytes=read(meshId);
        if(!bytes.byteLength)throw Error(`The textured mesh has no WebGPU ${label}.`);
        buffer=device.createBuffer({size:bytes.byteLength,usage:GPUBufferUsage.STORAGE|GPUBufferUsage.COPY_DST});
        device.queue.writeBuffer(buffer,0,bytes);
        cache.set(meshId,buffer);
        return buffer;
    }
    function surfaceTexture(id,srgb){
        const key=id+(srgb?":srgb":":linear");
        let texture=surfaceTextures.get(key);
        if(texture)return texture.view;
        const bytes=api.SurfaceTexture(id,device.limits.maxTextureDimension2D);
        if(bytes.byteLength<12)throw Error("The WebGPU surface texture is missing.");
        const header=new DataView(bytes.buffer,bytes.byteOffset,8);
        const width=header.getUint32(0,true),height=header.getUint32(4,true);
        if(!width||!height||width*height*4!==bytes.byteLength-8||
            Math.max(width,height)>device.limits.maxTextureDimension2D){
            throw Error("Invalid or unsupported WebGPU surface texture dimensions.");
        }
        texture=uploadTexture(width,height,bytes.subarray(8),srgb);
        surfaceTextures.set(key,texture);
        return texture.view;
    }
    function surfaceViews(surface){
        let views=surfaceViewSets.get(surface);
        if(views)return views;
        const bytes=api.SurfaceTextures(surface);
        if(bytes.byteLength!==16)throw Error("The WebGPU surface material is missing.");
        const ids=new Int32Array(bytes.buffer.slice(bytes.byteOffset,bytes.byteOffset+16));
        // 並びは基本色、法線、metallic と粗さ、発光。
        views=[surfaceTexture(ids[0],true),surfaceTexture(ids[1],false),surfaceTexture(ids[2],false),surfaceTexture(ids[3],true)];
        surfaceViewSets.set(surface,views);
        return views;
    }
    function surfaceGroup(meshId,surface,sourceId,mesh){
        if(!surface)return untexturedGroup;
        if(sourceId>=0){
            // スキニングする描画は、個体ごとの変形後の接線を使う。UV は元のメッシュの番号で引く。
            mesh.surfaceGroups??=new Map();
            let group=mesh.surfaceGroups.get(surface);
            if(!group){
                group=createSurfaceGroup(surfaceBuffer(surfaceUvs,sourceId,id=>api.MeshSurfaceUvs(id),"texture coordinates"),
                    mesh.tangents,surfaceViews(surface));
                mesh.surfaceGroups.set(surface,group);
            }
            return group;
        }
        const key=meshId+":"+surface;
        let group=surfaceGroups.get(key);
        if(group)return group;
        group=createSurfaceGroup(surfaceBuffer(surfaceUvs,meshId,id=>api.MeshSurfaceUvs(id),"texture coordinates"),
            surfaceBuffer(surfaceTangents,meshId,id=>api.MeshSurfaceTangents(id),"tangents"),surfaceViews(surface));
        surfaceGroups.set(key,group);
        return group;
    }
    const skinSources=new Map();
    const skinLayout=skinPipeline.getBindGroupLayout(0);
    function createSkinnedMesh(sourceId,paletteBytes){
        let source=skinSources.get(sourceId);
        if(!source){
            const data=api.SkinVertices(sourceId);
            const count=data.byteLength/(skinRestFloats*4);
            if(!Number.isInteger(count)||count===0)throw Error("Invalid WebGPU skin vertex data.");
            const buffer=device.createBuffer({label:"aige-skin-source",size:data.byteLength,
                usage:GPUBufferUsage.STORAGE|GPUBufferUsage.COPY_DST});
            device.queue.writeBuffer(buffer,0,data);
            source={buffer,count};
            skinSources.set(sourceId,source);
        }
        const buffer=device.createBuffer({label:"aige-skin-deformed",size:source.count*24,
            usage:GPUBufferUsage.STORAGE|GPUBufferUsage.VERTEX});
        const tangents=device.createBuffer({label:"aige-skin-tangents",size:source.count*16,usage:GPUBufferUsage.STORAGE});
        const palette=device.createBuffer({label:"aige-skin-palette",size:paletteBytes,
            usage:GPUBufferUsage.STORAGE|GPUBufferUsage.COPY_DST});
        const group=device.createBindGroup({layout:skinLayout,entries:[
            {binding:0,resource:{buffer:source.buffer}},
            {binding:1,resource:{buffer:palette}},
            {binding:2,resource:{buffer}},
            {binding:3,resource:{buffer:tangents}},
        ]});
        return {buffer,tangents,palette,group,count:source.count,sourceId};
    }
    function releaseMesh(mesh){
        mesh?.buffer.destroy();
        mesh?.tangents?.destroy();
        mesh?.palette?.destroy();
    }
    const objectUniforms=new Float32Array(uniformFloats);
    const objectUniformWords=new Uint32Array(objectUniforms.buffer);
    let hdr, depth, blit, meterGroup, previous, active = true, metering=false;
    let audio, audioEnabled=false;
    const soundBuffers=new Map();
    let playing=0;
    function prepareAudio(){
        if(audio||!globalThis.AudioContext)return;
        try{audio=new AudioContext();}
        catch(error){console.warn("CGE-AUDIO-DEVICE-ERROR",error);}
    }
    function unlockAudio(){
        audioEnabled=true;
        prepareAudio();
        if(audio?.state==="suspended")audio.resume().catch(error=>console.warn("CGE-AUDIO-DEVICE-ERROR",error));
    }
    globalThis.aigeGamePlaySound=(id,pcm,rate,channels,volume,pan)=>{
        if(!audioEnabled||audio?.state!=="running"||playing>=16)return false;
        let buffer=soundBuffers.get(id);
        if(!buffer){
            if(!pcm)return false;
            const samples=new DataView(pcm.buffer,pcm.byteOffset,pcm.byteLength);
            buffer=audio.createBuffer(channels,pcm.byteLength/2/channels,rate);
            for(let channel=0;channel<channels;channel++){
                const output=buffer.getChannelData(channel);
                for(let frame=0;frame<output.length;frame++)output[frame]=samples.getInt16((frame*channels+channel)*2,true)/32768;
            }
            soundBuffers.set(id,buffer);
        }
        const source=audio.createBufferSource(),gain=audio.createGain(),balance=audio.createStereoPanner();
        source.buffer=buffer;
        gain.gain.value=volume;
        balance.pan.value=pan;
        source.connect(gain).connect(balance).connect(audio.destination);
        source.addEventListener("ended",()=>{playing--;source.disconnect();gain.disconnect();balance.disconnect();},{once:true});
        source.start();
        playing++;
        return true;
    };
    function resize() {
        const width=Math.min(device.limits.maxTextureDimension2D,Math.max(1,Math.round(canvas.clientWidth*devicePixelRatio)));
        const height=Math.min(device.limits.maxTextureDimension2D,Math.max(1,Math.round(canvas.clientHeight*devicePixelRatio)));
        if(hdr && canvas.width===width && canvas.height===height) return;
        canvas.width=width;canvas.height=height;hdr?.destroy();depth?.destroy();
        api.Resize(width,height);
        hdr=device.createTexture({size:[width,height],format:"rgba16float",usage:GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING});
        depth=device.createTexture({size:[width,height],format:"depth24plus",usage:GPUTextureUsage.RENDER_ATTACHMENT});
        const hdrEntry={binding:1,resource:hdr.createView()};
        blit=device.createBindGroup({layout:present.getBindGroupLayout(0),
            entries:[hdrEntry,environmentEntry,{binding:3,resource:{buffer:exposureState}}]});
        meterGroup=device.createBindGroup({layout:meterPipeline.getBindGroupLayout(0),entries:[hdrEntry,binsEntry,paramsEntry]});
    }
    function updateExposure(encoder,enabled,elapsed) {
        if(!enabled){
            if(metering) device.queue.writeBuffer(exposureState,0,neutralExposure);
            metering=false;
            return;
        }
        const bytes=api.ExposureMetering();
        const settings=new Float32Array(bytes.buffer,bytes.byteOffset,5);
        if(!metering||settings.some((value,index)=>value!==exposureData[index])){
            device.queue.writeBuffer(exposureState,0,neutralExposure);
        }
        metering=true;
        exposureData.set(settings);
        exposureData[5]=elapsed/1000;
        device.queue.writeBuffer(exposureParams,0,exposureData);
        encoder.clearBuffer(exposureBins);
        const meter=encoder.beginComputePass({label:"aige-exposure-histogram"});
        meter.setPipeline(meterPipeline);
        meter.setBindGroup(0,meterGroup);
        meter.dispatchWorkgroups(Math.ceil(Math.min(canvas.width,256)/8),Math.ceil(Math.min(canvas.height,256)/8));
        meter.end();
        const adapt=encoder.beginComputePass({label:"aige-exposure-adapt"});
        adapt.setPipeline(adaptPipeline);
        adapt.setBindGroup(0,adaptGroup);
        adapt.dispatchWorkgroups(1);
        adapt.end();
    }
    function updateOcclusion(){
        const packet=api.AmbientOcclusion();
        const values=new Float32Array(packet.buffer,packet.byteOffset,packet.byteLength/4);
        const intensity=values[0]??0,radius=values[1]??0;
        if(intensity!==occlusionData[0]||radius!==occlusionData[1]){
            occlusionData[0]=intensity;occlusionData[1]=radius;
            device.queue.writeBuffer(occlusionBuffer,0,occlusionData);
        }
        if(intensity===0){
            receiverDepth?.destroy();
            receiverDepth=receiverView=undefined;
            occlusionGroup=inactiveOcclusion;
            return;
        }
        const width=Math.ceil(canvas.width/2),height=Math.ceil(canvas.height/2);
        if(receiverDepth?.width===width&&receiverDepth.height===height)return;
        receiverDepth?.destroy();
        receiverDepth=device.createTexture({size:[width,height],format:"depth24plus",
            usage:GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING});
        receiverView=receiverDepth.createView();
        occlusionGroup=bindReceiver(receiverView);
    }
    function updateIndirect(){
        const revision=api.IndirectLightRevision();
        if(revision===indirectRevision)return;
        const packet=api.IndirectLight();
        if(packet.byteLength){device.queue.writeBuffer(indirectBuffer,0,packet);}
        else if(indirectActive){device.queue.writeBuffer(indirectBuffer,0,inactiveIndirect);}
        indirectActive=packet.byteLength>0;
        indirectRevision=revision;
    }
    function updateSurfaceSkyOcclusion(){
        const revision=api.SurfaceSkyOcclusionRevision();
        if(revision===surfaceSkyOcclusionRevision)return;
        const packet=api.SurfaceSkyOcclusion();
        const previous=surfaceSkyOcclusion;
        surfaceSkyOcclusion=inactiveSkyOcclusion;
        if(packet.byteLength){
            surfaceSkyOcclusion=device.createBuffer({label:"aige-surface-sky",size:packet.byteLength,
                usage:GPUBufferUsage.STORAGE|GPUBufferUsage.COPY_DST});
            device.queue.writeBuffer(surfaceSkyOcclusion,0,packet);
        }
        inactiveOcclusion=bindReceiver(inactiveReceiverView);
        occlusionGroup=receiverView?bindReceiver(receiverView):inactiveOcclusion;
        if(previous!==inactiveSkyOcclusion)previous.destroy();
        surfaceSkyOcclusionRevision=revision;
    }
    function updateHeightFog(){
        const packet=api.HeightFog();
        const values=packet.length?new Float32Array(packet.buffer,packet.byteOffset,8):noFogData;
        if(values.some((value,index)=>value!==fogData[index])){
            fogData.set(values);
            device.queue.writeBuffer(fogBuffer,0,fogData);
        }
    }
    function stop(message) {
        if(!active) return;
        active=false;api.Stop();
        delete globalThis.aigeGamePlaySound;
        soundBuffers.clear();
        for(const mesh of meshes.values()){releaseMesh(mesh);}
        meshes.clear();
        for(const buffer of surfaceUvs.values()){buffer.destroy();}
        for(const buffer of surfaceTangents.values()){buffer.destroy();}
        surfaceUvs.clear();surfaceTangents.clear();
        for(const texture of surfaceTextures.values()){texture.resource.destroy();}
        surfaceTextures.clear();surfaceGroups.clear();surfaceViewSets.clear();
        emptyUvs.destroy();emptyTangents.destroy();whiteTexture.resource.destroy();
        for(const skin of skinSources.values()){skin.buffer.destroy();}
        skinSources.clear();
        audio?.close().catch(error=>console.warn("CGE-AUDIO-DEVICE-ERROR",error));
        exposureBins.destroy();exposureState.destroy();exposureParams.destroy();
        receiverDepth?.destroy();inactiveReceiver.destroy();occlusionBuffer.destroy();
        if(surfaceSkyOcclusion!==inactiveSkyOcclusion)surfaceSkyOcclusion.destroy();
        inactiveSkyOcclusion.destroy();
        fogBuffer.destroy();
        atlas.destroy();virtualProjectionBuffer.destroy();virtualTable.destroy();
        localData.destroy();localAtlas?.destroy();localProjections?.destroy();
        if(message) status.textContent=message;
    }
    function renderVirtualShadows(encoder,frame,enabled) {
        const scaleX=Math.hypot(shadowData[0],shadowData[4],shadowData[8]);
        const scaleY=Math.hypot(shadowData[1],shadowData[5],shadowData[9]);
        const coarseTexelMeters=2/(shadowSize*Math.max(scaleX,scaleY));
        const bytes=enabled?api.ShadowPagesForViewport(canvas.width,canvas.height,coarseTexelMeters):null;
        if(!bytes?.length){
            device.queue.writeBuffer(virtualTable,0,virtualOff);
            return;
        }
        const plan=new Float32Array(bytes.buffer,bytes.byteOffset,bytes.byteLength/4);
        device.queue.writeBuffer(virtualTable,0,plan.subarray(0,virtualUniformFloats));
        if(plan.length===virtualUniformFloats) return;
        let pageCount=0;
        for(let page=virtualUniformFloats;page<plan.length;page+=virtualPageHeader+plan[page+18]){
            virtualMatrices.set(plan.subarray(page,page+16),pageCount++*stride/4);
        }
        device.queue.writeBuffer(virtualProjectionBuffer,0,virtualMatrices.subarray(0,pageCount*stride/4));
        const shadows=encoder.beginRenderPass({label:"aige-virtual-shadow-pages",colorAttachments:[],depthStencilAttachment:{
            view:atlasView,depthLoadOp:atlasInitialized?"load":"clear",depthStoreOp:"store",depthClearValue:1
        }});
        let pageIndex=0;
        for(let page=virtualUniformFloats;page<plan.length;){
            const x=plan[page+16],y=plan[page+17],count=plan[page+18];
            shadows.setViewport(x,y,tileSize,tileSize,0,1);
            shadows.setScissorRect(x,y,tileSize,tileSize);
            // 既に描いた枠を保持したまま、今回更新する枠だけを消す。
            if(atlasInitialized){shadows.setPipeline(clearTile);shadows.draw(3);}
            shadows.setPipeline(shadowPipeline);
            shadows.setBindGroup(1,virtualWrite,[pageIndex++*stride]);
            page+=virtualPageHeader;
            for(let i=0;i<count;i++){
                const instance=plan[page++];
                const mesh=meshes.get(frame[headerSize+instance*drawStride]);
                shadows.setBindGroup(0,objects[instance].group);
                shadows.setVertexBuffer(0,mesh.buffer);
                shadows.draw(mesh.count);
            }
        }
        shadows.end();
        atlasInitialized=true;
    }
    const noLocalLights=new Float32Array(4);
    let localRevision=0;
    let localAtlasInitialized=false;
    function renderLocalLights(encoder,frame) {
        const revision=api.LocalLightPlanRevision();
        if(revision===localRevision) return;
        localRevision=revision;
        const bytes=api.LocalLightPlan();
        if(!bytes.length){device.queue.writeBuffer(localData,0,noLocalLights);return;}
        const plan=new Float32Array(bytes.buffer,bytes.byteOffset,bytes.byteLength/4);
        const start=plan[0]+1;
        device.queue.writeBuffer(localData,0,plan.subarray(1,start));
        if(start===plan.length) return;
        if(!localAtlas){
            const size=api.LocalShadowAtlasSize(),capacity=api.LocalShadowCapacity();
            localAtlas=device.createTexture({label:"aige-local-shadow-atlas",size:[size,size],format:"depth24plus",
                usage:GPUTextureUsage.RENDER_ATTACHMENT|GPUTextureUsage.TEXTURE_BINDING});
            localView=localAtlas.createView();
            shadowRead=makeShadowRead(localView);
            localProjections=device.createBuffer({size:capacity*stride,usage:GPUBufferUsage.UNIFORM|GPUBufferUsage.COPY_DST});
            localMatrices=new Float32Array(capacity*stride/4);
            localWrite=device.createBindGroup({layout:shadowWriteLayout,entries:[
                {binding:0,resource:{buffer:localProjections,size:shadowUniformBytes}}
            ]});
        }
        let slot=0;
        for(let page=start;page<plan.length;page+=virtualPageHeader+plan[page+18]){
            localMatrices.set(plan.subarray(page,page+16),slot++*stride/4);
        }
        device.queue.writeBuffer(localProjections,0,localMatrices.subarray(0,slot*stride/4));
        const tile=api.LocalShadowTileSize();
        const pass=encoder.beginRenderPass({label:"aige-local-shadow-pages",colorAttachments:[],depthStencilAttachment:{
            view:localView,depthLoadOp:localAtlasInitialized?"load":"clear",depthStoreOp:"store",depthClearValue:1
        }});
        slot=0;
        for(let page=start;page<plan.length;){
            const x=plan[page+16],y=plan[page+17],count=plan[page+18];
            pass.setViewport(x,y,tile,tile,0,1);
            pass.setScissorRect(x,y,tile,tile);
            if(localAtlasInitialized){pass.setPipeline(clearTile);pass.draw(3);}
            pass.setPipeline(shadowPipeline);
            pass.setBindGroup(1,localWrite,[slot++*stride]);
            page+=virtualPageHeader;
            for(let i=0;i<count;i++){
                const instance=plan[page++];
                const mesh=meshes.get(frame[headerSize+instance*drawStride]);
                pass.setBindGroup(0,objects[instance].group);
                pass.setVertexBuffer(0,mesh.buffer);
                pass.draw(mesh.count);
            }
        }
        pass.end();
        localAtlasInitialized=true;
    }
    const textLayer=document.querySelector("#screen-text");
    let screenTextRevision=-1;
    function updateScreenText(){
        const revision=api.ScreenTextRevision?.()??0;
        if(revision===screenTextRevision)return;
        screenTextRevision=revision;
        if(!textLayer)return;
        const texts=JSON.parse(api.ScreenTexts?.()??"[]");
        textLayer.replaceChildren(...texts.map(item=>{
            const element=document.createElement("div");
            element.textContent=item.text;
            Object.assign(element.style,{
                position:"absolute",whiteSpace:"pre",fontFamily:"system-ui,sans-serif",
                left:"calc("+(100*item.left)+"% + "+(item.offsetX/10.8)+"vmin)",
                top:"calc("+(100*item.top)+"% + "+(item.offsetY/10.8)+"vmin)",
                transform:"translate("+(-100*item.pivotX)+"%, "+(-100*item.pivotY)+"%)",
                fontSize:(item.size/10.8)+"vmin",textAlign:item.alignment,color:item.color
            });
            return element;
        }));
    }
    let padIndex=-1,padSnapshot=null,padPolling=true;
    function clearGamepad(){
        if(padIndex>=0)api.Gamepad(0,0,0,0,0,0,0);
        padIndex=-1;
        padSnapshot=null;
    }
    function pollGamepad(){
        if(!padPolling||!api.Gamepad||!navigator.getGamepads||!document.hasFocus())return;
        let pads;
        try{pads=navigator.getGamepads();}
        catch(error){if(error.name!=="SecurityError")throw error;padPolling=false;clearGamepad();return;}
        const usable=pad=>pad?.connected&&pad.mapping==="standard";
        const pad=usable(pads[padIndex])?pads[padIndex]:Array.prototype.find.call(pads,usable);
        if(!pad){clearGamepad();return;}
        if(padIndex!==pad.index){clearGamepad();padIndex=pad.index;}
        let buttons=0;
        for(let index=0;index<10;index++)if(pad.buttons[index]?.pressed)buttons|=1<<index;
        const axis=index=>Number.isFinite(pad.axes[index])?pad.axes[index]:0;
        const trigger=index=>Number.isFinite(pad.buttons[index]?.value)?pad.buttons[index].value:0;
        const next=[buttons,axis(0),-axis(1),axis(2),-axis(3),trigger(6),trigger(7)];
        if(!padSnapshot||next.some((value,index)=>value!==padSnapshot[index])){
            api.Gamepad(...next);
            padSnapshot=next;
        }
    }
    function draw(time) {
        if(!active) return;
        try {
            resize();
            pollGamepad();
            const elapsed=previous===undefined?0:Math.min(1000,Math.max(0,time-previous));
            const bytes=api.Frame(Math.round(elapsed*1000));
            updateScreenText();
            const frame=new Float32Array(bytes.buffer,bytes.byteOffset,bytes.byteLength/4);
            const frameWords=new Uint32Array(bytes.buffer,bytes.byteOffset,frame.length);
            updateOcclusion();
            updateIndirect();
            updateSurfaceSkyOcclusion();
            const y=1/Math.tan(frame[0]/2);
            const encoder=device.createCommandEncoder();
            let skinPass;
            for(let i=headerSize,instance=0;i<frame.length;i+=drawStride,instance++) {
                const id=frame[i];
                const revision=frameWords[i+meshRevisionOffset];
                const sourceId=frame[i+skinSourceOffset]-1;
                let mesh=meshes.get(id);
                if(sourceId>=0&&mesh?.revision!==revision){
                    const pose=api.SkinPose(id);
                    const values=new Float32Array(pose.buffer,pose.byteOffset,pose.byteLength/4);
                    const paletteBytes=pose.byteLength-24;
                    if(!mesh||mesh.sourceId!==sourceId||mesh.palette.size!==paletteBytes){
                        releaseMesh(mesh);
                        mesh=createSkinnedMesh(sourceId,paletteBytes);
                        meshes.set(id,mesh);
                    }
                    const center=values.subarray(0,3),extent=values.subarray(3,6);
                    mesh.bounds={center,extent};
                    mesh.revision=revision;
                    device.queue.writeBuffer(mesh.palette,0,pose.subarray(24));
                    if(!skinPass){
                        skinPass=encoder.beginComputePass({label:"aige-skinning"});
                        skinPass.setPipeline(skinPipeline);
                    }
                    skinPass.setBindGroup(0,mesh.group);
                    const groups=Math.ceil(mesh.count/64);
                    const columns=Math.min(groups,device.limits.maxComputeWorkgroupsPerDimension);
                    skinPass.dispatchWorkgroups(columns,Math.ceil(groups/columns));
                }else if(!mesh||(sourceId<0&&mesh.revision!==revision)){
                    const data=api.Mesh(id);
                    const reuse=mesh?.buffer?.size===data.byteLength;
                    if(!reuse){releaseMesh(mesh);}
                    const buffer=reuse?mesh.buffer:device.createBuffer({size:data.byteLength,usage:GPUBufferUsage.VERTEX|GPUBufferUsage.COPY_DST});
                    device.queue.writeBuffer(buffer,0,data);
                    meshes.set(id,{buffer,count:data.byteLength/24,bounds:meshBounds(data),revision});
                }
                if(!objects[instance]){
                    const buffer=device.createBuffer({label:"aige-object-"+instance,size:uniformFloats*4,usage:GPUBufferUsage.UNIFORM|GPUBufferUsage.COPY_DST});
                    const group=device.createBindGroup({layout:objectLayout,entries:[{binding:0,resource:{buffer}}]});
                    objects.push({buffer,group,uploaded:new Uint32Array(uniformFloats),initialized:false});
                }
                objectUniforms.set(frame.subarray(i+1,i+21));
                objectUniforms[20]=y*canvas.height/canvas.width;
                objectUniforms[21]=y;
                objectUniforms[22]=frame[1];
                objectUniforms[23]=frame[2];
                objectUniforms.set(frame.subarray(i+21,i+meshRevisionOffset),24);
                objectUniforms.set(frame.subarray(3,10),52);
                objectUniforms[materialUniformOffset]=frame[i+roughnessOffset];
                objectUniforms[materialUniformOffset+1]=frame[i+metallicOffset];
                objectUniforms.set(frame.subarray(i+emissiveOffset,i+emissiveOffset+3),emissiveUniformOffset);
                const object=objects[instance];
                let dirty=!object.initialized;
                for(let word=0;!dirty&&word<uniformFloats;word++){
                    dirty=objectUniformWords[word]!==object.uploaded[word];
                }
                if(dirty){
                    device.queue.writeBuffer(object.buffer,0,objectUniforms);
                    object.uploaded.set(objectUniformWords);
                    object.initialized=true;
                }
            }
            skinPass?.end();
            const hasShadow=projectShadow(frame,meshes,shadowData);
            shadowData.set(frame.subarray(17,20),20);
            shadowData.set(frame.subarray(25,28),24);
            shadowData.set(frame.subarray(11,14),28);
            device.queue.writeBuffer(shadowBuffer,0,shadowData);
            environmentData.set(frame.subarray(20,24));
            environmentData[4]=frame[24]??0;
            environmentData[5]=frame.length?1/y:0;
            environmentData[6]=canvas.width;
            environmentData[7]=canvas.height;
            environmentData[8]=frame[28]??0;
            const skyBytes=api.Atmosphere();
            const skyParameters=new Float32Array(skyBytes.buffer,skyBytes.byteOffset,skyBytes.byteLength/4);
            updateHeightFog();
            environmentData[9]=skyParameters.length===52?1:0;
            environmentData.set(frame.subarray(11,14),12);
            environmentData.set(frame.subarray(3,6),16);
            environmentData[19]=Math.max(-1,Math.min(1,dot(frame.subarray(11,14),frame.subarray(3,6))));
            environmentData.set(frame.subarray(14,17),20);
            device.queue.writeBuffer(environmentBuffer,0,environmentData);
            if(environmentData[9]>0)updateSky(encoder,skyParameters,environmentData[19]);
            if(hasShadow){
                const shadows=encoder.beginRenderPass({label:"aige-directional-shadows",colorAttachments:[],depthStencilAttachment:{
                    view:shadowView,depthLoadOp:"clear",depthStoreOp:"store",depthClearValue:1}});
                shadows.setPipeline(shadowPipeline);
                shadows.setBindGroup(1,shadowWrite,[0]);
                for(let i=headerSize,instance=0;i<frame.length;i+=drawStride,instance++){
                    if(!(frame[i+drawFlagsOffset]&castsShadow)) continue;
                    const mesh=meshes.get(frame[i]);
                    shadows.setBindGroup(0,objects[instance].group);
                    shadows.setVertexBuffer(0,mesh.buffer);
                    shadows.draw(mesh.count);
                }
                shadows.end();
            }
            renderVirtualShadows(encoder,frame,hasShadow);
            renderLocalLights(encoder,frame);
            if(receiverView){
                const receiver=encoder.beginRenderPass({label:"aige-ambient-receiver-depth",colorAttachments:[],depthStencilAttachment:{
                    view:receiverView,depthLoadOp:"clear",depthStoreOp:"store",depthClearValue:1}});
                receiver.setPipeline(receiverPipeline);
                for(let i=headerSize,instance=0;i<frame.length;i+=drawStride,instance++){
                    if(frame[i+drawFlagsOffset]&hiddenFromCamera) continue;
                    const mesh=meshes.get(frame[i]);
                    receiver.setBindGroup(0,objects[instance].group);
                    receiver.setVertexBuffer(0,mesh.buffer);
                    receiver.draw(mesh.count);
                }
                receiver.end();
            }
            const pass=encoder.beginRenderPass({colorAttachments:[{view:hdr.createView(),loadOp:"clear",storeOp:"store",clearValue:[3.84,4.64,5.6,0]}],
                depthStencilAttachment:{view:depth.createView(),depthLoadOp:"clear",depthStoreOp:"discard",depthClearValue:1}});
            if(environmentData[3]>0||environmentData[9]>0){
                pass.setPipeline(skyPipeline);
                pass.setBindGroup(0,skyGroup);
                pass.draw(3);
            }
            pass.setPipeline(geometry);
            pass.setBindGroup(1,shadowRead);
            pass.setBindGroup(2,occlusionGroup);
            let previousSurface;
            for(let i=headerSize,instance=0;i<frame.length;i+=drawStride,instance++){
                if(frame[i+drawFlagsOffset]&hiddenFromCamera) continue;
                const id=frame[i],mesh=meshes.get(id);
                const surface=surfaceGroup(id,frame[i+surfaceOffset],frame[i+skinSourceOffset]-1,mesh);
                if(surface!==previousSurface){pass.setBindGroup(3,surface);previousSurface=surface;}
                pass.setBindGroup(0,objects[instance].group);
                pass.setVertexBuffer(0,mesh.buffer);
                pass.draw(mesh.count);
            }
            pass.end();
            updateExposure(encoder,frame[6]===1,elapsed);
            const screen=encoder.beginRenderPass({colorAttachments:[{view:surface.getCurrentTexture().createView(),loadOp:"clear",storeOp:"store",clearValue:[0,0,0,1]}]});
            screen.setPipeline(present);screen.setBindGroup(0,blit);screen.draw(3);screen.end();
            device.queue.submit([encoder.finish()]);
            // 初回の素材準備はゲーム内の経過時間に含めない。
            previous=previous===undefined?performance.now():time;
            status.textContent="";requestAnimationFrame(draw);
        }catch(error){stop(error.message);console.error(error);}
    }
    const saveScope=new URL(".",location.href).pathname;
    globalThis.aigeGameReadSave=key=>localStorage.getItem("aige-game:"+saveScope+key);
    globalThis.aigeGameWriteSave=(key,value)=>localStorage.setItem("aige-game:"+saveScope+key,value);
    api.Start();
    const physicsDiagnostics=document.querySelector("#physics-diagnostics");
    if(physicsDiagnostics&&new URLSearchParams(location.search).get("physics")==="1"){
        api.EnableSpherePrecisionCapture();
        const report=physicsDiagnostics.querySelector("pre");
        physicsDiagnostics.querySelector("button").addEventListener("click",()=>{
            try{
                const snapshot=api.ReadPhysicsDiagnostics();
                report.textContent=snapshot?JSON.stringify(JSON.parse(snapshot),null,2):"物理ワールドを準備しています。";
            }catch(error){report.textContent=error.message;}
        });
        physicsDiagnostics.hidden=false;
    }
    if(api.SetFrameProfiling&&new URLSearchParams(location.search).get("profile")==="ecs"){
        api.SetFrameProfiling(true);
        window.aigeEcsProfile=()=>JSON.parse(api.ReadFrameProfile()||"null");
    }
    prepareAudio();
    const held=new Set();
    window.addEventListener("keydown",e=>{
        if(!active||e.repeat||(e.target instanceof Node&&physicsDiagnostics?.contains(e.target))) {return;}
        unlockAudio();held.add(e.keyCode);api.Key(e.keyCode,true);
    });
    window.addEventListener("keyup",e=>{if(active&&held.delete(e.keyCode)){api.Key(e.keyCode,false);}});
    let pointer = null;
    function point(e, button = -1) {
        const area = canvas.getBoundingClientRect();
        const x = (e.clientX - area.left) / area.width;
        const y = (e.clientY - area.top) / area.height;
        api.Point(x,y,x>=0&&x<1&&y>=0&&y<1,button);
    }
    function cancelPointer() {
        if(pointer===null) return;
        pointer=null;
        api.Point(0,0,false,0);
    }
    function releaseInput(){
        if(!active) return;
        for(const key of held) api.Key(key,false);
        held.clear();
        cancelPointer();
        clearGamepad();
    }
    window.addEventListener("blur",releaseInput);
    document.addEventListener("visibilitychange",()=>{if(document.hidden)releaseInput();});
    canvas.addEventListener("contextmenu",e=>e.preventDefault());
    canvas.addEventListener("pointerdown",e=>{
        if(!active||!e.isPrimary) return;
        unlockAudio();
        if(e.button===2){ canvas.requestPointerLock()?.catch(()=>{});return; }
        if(e.button!==0||document.pointerLockElement===canvas) return;
        pointer=e.pointerId;
        canvas.setPointerCapture(pointer);
        point(e,1);
    });
    canvas.addEventListener("pointermove",e=>{
        if(active&&e.isPrimary&&document.pointerLockElement!==canvas) point(e);
    });
    canvas.addEventListener("pointerup",e=>{
        if(!active||pointer!==e.pointerId) return;
        pointer=null;
        point(e,0);
    });
    canvas.addEventListener("pointercancel",e=>{if(active&&pointer===e.pointerId) cancelPointer();});
    canvas.addEventListener("lostpointercapture",e=>{if(active&&pointer===e.pointerId) cancelPointer();});
    canvas.addEventListener("mousemove",e=>{if(active && document.pointerLockElement===canvas) api.Look(e.movementX,e.movementY);});
    device.lost.then(info=>stop(info.message||"WebGPU デバイスとの接続が切れました。"));
    window.addEventListener("pagehide",()=>stop(),{once:true});requestAnimationFrame(draw);
}
start().catch(error=>{status.textContent=error.message;console.error(error);});
