import {writeFile} from "node:fs/promises";
import path from "node:path";
import {setTimeout as delay} from "node:timers/promises";

const scenePath="Gizmo/Scenes/Box.json";

export async function prepareBrowserScene(send){
    await send("Emulation.setDeviceMetricsOverride",{width:1280,height:720,deviceScaleFactor:1,mobile:false});
    const scene={root:{id:"root",name:"Root",components:[],children:[{
        id:"box",name:"Box",children:[],components:[
            {type:"CSharpGameEngine.Entities.Transform",members:{Position:{R:0,U:0,F:0},Scale:{R:2,U:2,F:2}}},
            {type:"CSharpGameEngine.Runtime.Windows.PrimitiveMesh",members:{Type:"Box"}}
        ]
    }]}};
    await send("Page.addScriptToEvaluateOnNewDocument",{source:`
        window.sceneFixture=import("/studio-storage.js").then(async store=>{
            const path=${JSON.stringify(scenePath)};
            if(!JSON.parse(await store.listFiles()).includes(path)){
                await store.saveText(path,${JSON.stringify(JSON.stringify(scene))},null);
            }
        });
        if(typeof GPUQueue!=="undefined"){
            const write=GPUQueue.prototype.writeBuffer;
            GPUQueue.prototype.writeBuffer=function(buffer,offset,data,start=0,...rest){
                const view=ArrayBuffer.isView(data);
                const source=view?data.buffer:data;
                const at=view?data.byteOffset+start*data.BYTES_PER_ELEMENT:start;
                if(buffer.label==="aige-camera"){
                    window.sceneSelected=new DataView(source,at,32).getFloat32(28,true);
                }
                const stride=23;
                if(buffer.size===72*stride*4){
                    const vertices=new Float32Array(source,at,72*stride);
                    const center=[0,0,0];
                    for(let i=36*stride;i<vertices.length;i+=stride){
                        for(let axis=0;axis<3;axis++)center[axis]+=vertices[i+axis]/36;
                    }
                    window.sceneWallCenter=center;
                }
                if(buffer.size===36*stride*4||buffer.size===72*stride*4)window.sceneGeometryUploaded=true;
                return write.call(this,buffer,offset,data,start,...rest);
            };
        }
    `});
}

export async function verifyBrowserScene(send,evidence){
    const read=async expression=>{
        const result=await send("Runtime.evaluate",{expression,awaitPromise:true,returnByValue:true});
        if(result.exceptionDetails)throw Error(result.exceptionDetails.exception?.description??result.exceptionDetails.text);
        return result.result.value;
    };
    const capture=async name=>{
        const {data}=await send("Page.captureScreenshot",{format:"png"});
        if(name)await writeFile(path.join(evidence,name+".png"),Buffer.from(data,"base64"));
        return data;
    };
    async function until(expression,label,seconds=20,afterNavigation=false){
        const deadline=Date.now()+seconds*1000;
        while(Date.now()<deadline){
            try{
                if(await read(expression))return;
            }catch(error){
                if(!afterNavigation||!/navigated|context was destroyed|Cannot find context/i.test(error.message))throw error;
            }
            await delay(180);
        }
        await capture("failed-"+label);
        throw Error("ブラウザー版 Studio: "+label);
    }
    async function mouse(type,x,y,buttons,modifiers=0){
        await send("Input.dispatchMouseEvent",{type,x,y,buttons,modifiers,
            ...(type==="mouseMoved"?{}:{button:"left",clickCount:1})});
    }
    async function click(x,y){
        await mouse("mouseMoved",x,y,0);
        await mouse("mousePressed",x,y,1);
        await mouse("mouseReleased",x,y,0);
    }
    // Skia の文字の実表示位置は日本語フォントの読み込みで変わる。
    async function pixels(x,y,width,height,analyze){
        const png=await capture();
        return read(`(async()=>{
            const image=await createImageBitmap(await(await fetch("data:image/png;base64,${png}")).blob());
            const canvas=document.createElement("canvas");
            canvas.width=image.width; canvas.height=image.height;
            const ctx=canvas.getContext("2d"); ctx.drawImage(image,0,0); image.close();
            const width=${width},height=${height};
            const {data}=ctx.getImageData(${x},${y},width,height);
            ${analyze}
        })()`);
    }
    async function textRow(x,y,width,height){
        return y+await pixels(x,y,width,height,`
            let best=-1,row=0;
            for(let y=0;y<height;y++){
                let count=0;
                for(let x=0;x<width;x++){
                    const i=(y*width+x)*4;
                    if(data[i]>145&&data[i+1]>145&&data[i+2]>145)count++;
                }
                if(count>best&&count<width-4){best=count;row=y;}
            }
            if(best<3)throw Error("一覧の項目が表示されていません。");
            return row;`);
    }
    async function save(){
        const column=await pixels(850,0,430,28,`
            // ツールバー左端の検索と保存には同じ幅の2文字ラベルがある。
            for(let y=1;y<height;y++){
                const spans=[];
                for(let x=0;x<width;){
                    if(data[(y*width+x)*4]<=50){x++;continue;}
                    const from=x;
                    while(x<width&&data[(y*width+x)*4]>50)x++;
                    if(x-from>=14)spans.push([from,x]);
                }
                if(spans.length>=4){
                    const [search,save]=spans;
                    if(save[0]-search[1]<7&&Math.abs(search[1]-search[0]-save[1]+save[0])<=4){
                        return (save[0]+save[1])/2;
                    }
                }
            }
            throw Error("保存ボタンが見つかりません。");`);
        await click(850+column,14);
    }
    async function openScene(){
        await read("window.sceneFixture");
        const deadline=Date.now()+30000;
        while(Date.now()<deadline){
            // 枠線直下の項目にファイル名が描画されてから選択する。
            const row=await pixels(117,75,220,61,`
                for(let y=0;y<34;y++){
                    if(data[(y*width+200)*4]<110)continue;
                    if(data[(y*width+196)*4]!==data[(y*width+200)*4])continue;
                    for(let line=y+4;line<y+19;line++){
                        let letters=0;
                        for(let x=6;x<140;x++)if(data[(line*width+x)*4]>150)letters++;
                        if(letters>10)return y+10;
                    }
                }
                return null;`);
            if(row!==null){
                await click(168,75+row);
                await delay(300);
                let openY;
                try{openY=await textRow(119,634,82,32);}catch{continue;}
                await click(169,openY);
                await delay(400);
                await click(57,44);
                await delay(600);
                if(await read("window.sceneGeometryUploaded===true"))return;
            }
            await delay(200);
        }
        await capture("studio-open-failed");
        throw Error("一覧のシーンをビューポートに表示できません。");
    }
    await openScene();
    await delay(500);
    await click(664,369);
    await until("window.sceneSelected>=0","選択");
    let grip;
    for(let attempt=0;attempt<15&&!grip;attempt++){
        grip=await pixels(352,112,618,425,`
        let left=width,right=-1,sum=0,count=0;
        for(let i=0;i<data.length;i+=4){
            if(data[i]>205&&data[i+1]<150&&data[i+2]<155){
                const x=(i/4)%width;
                left=Math.min(left,x);right=Math.max(right,x);sum+=Math.floor(i/4/width);count++;
            }
        }
        return count>=4?{x:352+Math.round((left+right)/2),y:112+Math.round(sum/count)}:null;`);
        if(!grip)await delay(200);
    }
    if(!grip){
        await capture("studio-gizmo-missing");
        throw Error("移動ハンドルが表示されていません。");
    }
    const before=await read("gameProbe.camera[0]");
    await mouse("mousePressed",grip.x,grip.y,1);
    await mouse("mouseMoved",grip.x+47,grip.y,1,8);
    await until("gameProbe.camera[0]>"+(before+.01),"Shift追従");
    const during=await read("gameProbe.camera[0]");
    await mouse("mouseMoved",grip.x+78,grip.y,1);
    await mouse("mouseReleased",grip.x+78,grip.y,0);
    await delay(400);
    const after=await read("gameProbe.camera[0]");
    if(Math.abs(after-during)>.01)throw Error("Shift 解除後もカメラが移動しました。");
    const nodes='import("/studio-storage.js").then(s=>s.readText('+JSON.stringify(scenePath)+')).then(r=>JSON.parse(JSON.parse(r).text).root.children)';
    await save();
    await until(nodes+".then(n=>n[0].components[0].members.Position.R>0)","移動の保存");
    await click(580,270);
    await click(1020,42);
    await delay(300);
    await click(1045,89);
    await delay(450);
    await save();
    await until(nodes+'.then(n=>n.some(v=>v.name==="Wall"))',"壁の保存");
    let saved=await read(nodes);
    let wall=saved.find(v=>v.name==="Wall");
    let position=wall.components.find(c=>c.type.endsWith(".Transform")).members.Position;
    if(position.R===0&&position.F===0)throw Error("壁が選択した表面に配置されていません。");
    await capture("studio-wall-saved");
    await click(1008,216);
    await click(998,44);
    await delay(350);
    await capture("studio-coordinate-fields");
    const oldPosition=position;
    async function key(key,code,virtualKey,modifiers=0){
        const args={key,code,windowsVirtualKeyCode:virtualKey,modifiers};
        await send("Input.dispatchKeyEvent",{type:"rawKeyDown",...args});
        await send("Input.dispatchKeyEvent",{type:"keyUp",...args});
    }
    async function enterCoordinate(value){
        await click(1180,220);
        await key("a","KeyA",65,2);
        await send("Input.insertText",{text:value});
    }
    async function applyCoordinate(){
        const row=await textRow(984,601,50,25);
        await click(1007,row);
    }
    const text='import("/studio-storage.js").then(s=>s.readText('+JSON.stringify(scenePath)+')).then(r=>JSON.parse(r).text)';
    const coordinateText=source=>{
        const wallOffset=source.lastIndexOf('"name": "Wall"');
        const position=source.slice(wallOffset).match(/"Position"\s*:\s*\{([^}]+)\}/);
        if(!position)throw Error("保存済みの壁の位置が見つかりません。");
        return Object.fromEntries([...position[1].matchAll(/"([RUF])"\s*:\s*([^,\s}]+)/g)].map(([,axis,value])=>[axis,value]));
    };
    const originalCoordinates=coordinateText(await read(text));
    const savedCoordinateCases=[];
    for(const value of ["0","1.2300","-0.000001","4503599627370497.01234567890123456789","2.1234567890123456789"]){
        await enterCoordinate(value);
        await applyCoordinate();
        await save();
        await until(`${text}.then(s=>(${coordinateText})(s).U===${JSON.stringify(value)})`,"座標の保存 "+value);
        const coordinates=coordinateText(await read(text));
        if(coordinates.U!==value||coordinates.R!==originalCoordinates.R||coordinates.F!==originalCoordinates.F){
            throw Error("座標の元の桁が変わりました: "+value);
        }
        savedCoordinateCases.push(coordinates);
    }
    await writeFile(path.join(evidence,"studio-coordinate-boundaries.json"),JSON.stringify(savedCoordinateCases,null,2));
    await enterCoordinate("2.1234567890123456789");
    await delay(250);
    await capture("studio-coordinate-focused");
    await applyCoordinate();
    await save();
    await until(text+'.then(s=>s.includes("2.1234567890123456789"))',"座標全桁の保存");
    saved=await read(nodes);
    wall=saved.find(v=>v.name==="Wall");
    position=wall.components.find(c=>c.type.endsWith(".Transform")).members.Position;
    if(oldPosition.R!==position.R||oldPosition.F!==position.F)throw Error("未編集の座標が変化しました。");
    await click(1268,14);
    await delay(350);
    await capture("studio-coordinate-settings");
    const preferences='import("/studio-storage.js")';
    const initialDigits=await read(preferences+".then(s=>s.readCoordinateDigits())");
    if(initialDigits!==-1)throw Error("新しいブラウザーの座標表示設定に以前の値が残っています。");
    await click(1238,304);
    await delay(250);
    // Font loading can move the popup rows. Select by keyboard once the combo box is open.
    await key("Home","Home",36);
    for(let index=0;index<4;index++)await key("ArrowDown","ArrowDown",40);
    await key("Enter","Enter",13);
    await until(preferences+".then(async s=>(await s.readCoordinateDigits())===4)","設定で4桁に変更");
    await click(580,200);
    await read("window.oldScenePage=true");
    await send("Page.reload");
    await until("!window.oldScenePage&&window.gameProbe?.frames>=3&&[...document.querySelectorAll('.uno-loader')].every(l=>getComputedStyle(l).display==='none')","ページの再読込",180,true);
    await openScene();
    const restoredDigits=await read(preferences+".then(s=>s.readCoordinateDigits())");
    if(restoredDigits!==4)throw Error("再読込後に座標表示設定を復元できません。");
    await until("window.sceneWallCenter?.length===3","壁の再描画");
    const center=await read("window.sceneWallCenter");
    const reloadedCoordinates=coordinateText(await read(text));
    if(reloadedCoordinates.R!==originalCoordinates.R||reloadedCoordinates.F!==originalCoordinates.F||
        reloadedCoordinates.U!=="2.1234567890123456789"){
        throw Error("表示桁数変更とページ再読込の後に座標の全桁を復元できません。");
    }
    if(JSON.stringify(await read(nodes))!==JSON.stringify(saved)||
        center.some((value,i)=>Math.abs(value-[position.R,position.U,position.F][i])>.001)){
        throw Error("再読込した壁の参照または描画位置に差があります。");
    }
    await capture("studio-wall-reopened");
    return {wall:wall.id,position,center,camera:{before,during,after},opfs:true,initialDigits,restoredDigits};
}
