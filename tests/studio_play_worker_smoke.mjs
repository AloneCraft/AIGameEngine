// ブラウザー版 Studio の「実行」で、作り直したゲームの dll を配る部分（studio-play-worker.js）を、ブラウザーなしで確かめる。
// 使い方: node tests/studio_play_worker_smoke.mjs
import assert from "node:assert/strict";
import {readFile} from "node:fs/promises";
import vm from "node:vm";

const source=await readFile(new URL("../Studio.Desktop/wwwroot/studio-play-worker.js",import.meta.url),"utf8");

/** 束と、この実行で作った物だけを持つ、見かけの作業フォルダー。 */
function serve(files){
    const folder=at=>({getDirectoryHandle:async name=>folder(at+name+"/"),getFileHandle:async name=>{
        if(!(at+name in files))throw new Error("ありません: "+at+name);
        return {getFile:async()=>new Blob([files[at+name]])};
    }});
    let answer;
    const self={registration:{scope:"https://studio.test/play/"},addEventListener:(kind,run)=>{if(kind==="fetch")answer=run;}};
    vm.runInNewContext(source,{self,location:{origin:"https://studio.test"},navigator:{storage:{getDirectory:async()=>folder("")}},URL,Response,DecompressionStream,Map,decodeURIComponent,JSON,String,Error});
    return path=>new Promise(done=>answer({request:{url:"https://studio.test/play/Game/run1/"+path},respondWith:done}));
}
function kit(list,plan){
    const start="before/*json-start*/"+list+"/*json-end*/after",root="aigameengine-studio/Game/.cge/";
    return {
        [root+"browser-kit/kit.json"]:JSON.stringify({Pages:[{Name:"_framework/dotnet.js",At:0,Size:Buffer.byteLength(start),Packed:false},{Name:"_framework/Game.dll",At:0,Size:1,Packed:false}]}),
        [root+"browser-kit/kit.bin"]:start,
        [root+"browser-run/run.json"]:JSON.stringify({run:"run1",game:"Game",kind:"full",assembly:"_framework/Game.dll",...plan}),
        [root+"browser-run/game.dll"]:"作り直した dll"
    };
}

const was="sha256-a+b/c=",hash="sha256-d+e/f=";
const list=JSON.stringify({resources:{assembly:[{name:"Engine.dll",hash:"sha256-other="},{name:"Game.dll",hash:was}]}});
// 印の「+」は、一覧を書いた道具によって、そのままのことも、\u002B のこともある。
for(const [name,written] of [["そのまま",list],["\\u002B",list.replaceAll("+","\\u002B")]]){
    const answer=await serve(kit(written,{hash}))("_framework/dotnet.js"),text=await answer.text();
    assert.equal(answer.status,200,name+": "+text);
    const sent=JSON.parse(text.slice(text.indexOf("/*json-start*/")+14,text.indexOf("/*json-end*/")));
    assert.deepEqual(sent.resources.assembly,[{name:"Engine.dll",hash:"sha256-other="},{name:"Game.dll",hash}],name);
    assert.ok(text.startsWith("before/*json-start*/")&&text.endsWith("/*json-end*/after"),name);
}
{
    // 作り直した dll を返す。
    assert.equal(await (await serve(kit(list,{hash}))("_framework/Game.dll")).text(),"作り直した dll");
}
{
    // 一覧にゲームの dll がなければ、古い版を動かさずに断る。
    const answer=await serve(kit(JSON.stringify({resources:{assembly:[]}}),{hash}))("_framework/dotnet.js");
    assert.equal(answer.status,500);
}
console.log("合格");
