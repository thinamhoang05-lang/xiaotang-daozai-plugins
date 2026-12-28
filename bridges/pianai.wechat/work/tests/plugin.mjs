import fs from 'node:fs';
import vm from 'node:vm';
import assert from 'node:assert/strict';
import {resolve} from 'node:path';
const plugin=resolve(process.argv[2]||'../../plugins/pianai.wechat');
const context=vm.createContext({});
const source=fs.readFileSync(resolve(plugin,'main.js'),'utf8');
const manifest=JSON.parse(fs.readFileSync(resolve(plugin,'plugin.json'),'utf8'));
const bridge=fs.readFileSync(new URL('../bridge/Island.cs',import.meta.url),'utf8');
const {createHash}=await import('node:crypto');
// A market upgrade must retain all prior capability declarations and choice values.
for(const old of ['status.page','timer','action','settings','island.pinned','notice'])assert(manifest.capabilities.includes(old));
const mode=manifest.settings.find(s=>s.key==='compact');
assert.equal(mode.default,'new');assert.equal(mode.type,'choice');
for(const value of ['new','quiet','keep'])assert(mode.choices.some(c=>c.value===value));
assert.equal(manifest.version,'1.1.0');
assert.equal(manifest.id,'pianai.wechat');
assert(manifest.capabilities.includes('status.canvas')&&manifest.capabilities.includes('island.pinned'));
assert(!bridge.includes('"notify"') && !source.includes('.notice'));
assert(bridge.includes(createHash('sha256').update(source.replace(/\r\n/g,"\n")).digest('hex').toUpperCase()));
vm.runInContext(source,context,{timeout:1200});
const serial='abcd'.repeat(8);
function input(phase,extra={}){
 const state={v:1,phase,bound:true,active:true,preview:true,host:true,hostPreview:true,
  contact:"SECRET_CONTACT",message:"SECRET_BODY",line:"周末见",serial,...extra};
 return {source:{status:"ready",text:JSON.stringify(state)},settings:{compact:"new"},supports_pinned_primary:true,supports_pinned_side_canvas:true,now:1700012345000};
}
function safe(v){
 assert(!v.notice && !v.notices && !v.storage && !v.notification);
 assert(!JSON.stringify(v).includes('SECRET'));
 assert(!JSON.stringify(v.status).includes('周末见'));
 if(v.pinned){
  assert(!v.pinned.icon && !v.pinned.text && !v.pinned.value && !JSON.stringify(v.pinned).includes('偏爱'));
  assert(v.pinned.canvas.nodes.length<=1 && v.pinned.canvas.height===22);
  assert(!v.pinned.canvas.nodes.length || v.pinned.canvas.nodes[0].text.length);
  assert.deepEqual(v.pinned.canvas.nodes.map(n=>n.text),v.pinned.side_canvas.nodes.map(n=>n.text));
 }
}
let cases=0;
for(const key of Object.keys(context.phases))for(const active of [false,true])for(const bound of [false,true])
for(const recent of [false,true])for(const host of [false,true])for(const preview of [false,true])
for(const hostPreview of [false,true])for(const fullscreen of [true,false])for(const avoidBrowser of [true,false]){
 const i=input(key,{active,bound,recent,host,preview,hostPreview,fullscreen,avoidBrowser});
 const v=context.refresh(i);safe(v);
 assert(v.status.label && v.status.actions.length<=3);
 assert.equal(!!v.pinned,active && bound);
 const visible=active&&bound&&recent&&host&&['ready','toast'].includes(key);
 if(visible){
  assert.equal(v.pinned.canvas.nodes.length,1);
  assert.equal(v.status.expires_at-v.status.observed_at,20);
  assert.equal(v.pinned.canvas.nodes[0].text,preview&&hostPreview?'周末见':'新消息');
  assert.equal(v.pinned.primary.view,'home');assert.equal(v.pinned.canvas.width,156);
  assert.equal(v.pinned.canvas.nodes[0].loop.kind,'flow');
  assert.equal(v.pinned.canvas.fit_width,true);
 }else if(v.pinned){
  assert.equal(v.pinned.canvas.width,1);assert.equal(v.pinned.canvas.nodes.length,0);
  assert(!v.pinned.primary);
 }
 for(const a of v.status.actions){
    const res=context.action({...i,action:a});safe(res);assert.equal(res.request.body.command,a.id);
    assert.deepEqual(Object.keys(res.request.body).sort(),a.id==='dismiss'?['command','serial']:['command']);
    assert(!JSON.stringify(res.request).includes('周末见'));
    const write={...JSON.parse(i.source.text),accepted:true};delete write.line;
    if(a.id==="dismiss"||a.id==="pause")write.recent=false;
    const after=context.action({...i,action:{...a,lastWrite:{status:200,body:write}}});
    safe(after);assert(!after.request);
    if(a.id==='dismiss'||a.id==='pause')assert(!JSON.stringify(after).includes('周末见'));
 }
 cases++;
}
for(const compact of ['quiet','new','keep']){
 const chosen={...input('ready',{recent:true}),settings:{compact},supports_notice_open_page:true};
 const incoming=context.refresh(chosen);
 safe(incoming);assert.equal(incoming.pinned.canvas.nodes[0].text,'周末见');
 assert.equal(incoming.status.summary.includes('微信读完后'),compact!=='keep');
 const empty=context.refresh({...chosen,source:input('ready',{recent:false}).source});
 safe(empty);assert.equal(empty.pinned.canvas.nodes.length,0);
}
for(const bad of [{},{source:{status:'offline'}},{source:{status:'ready',text:'{' }},input("__proto__"),input('invalid'),input('constructor')]){
 const out=context.refresh(bad);assert(!out.pinned&&!out.request&&!out.notice);
}
const make=line=>context.refresh(input('ready',{line,recent:true})).pinned.canvas.nodes[0]?.text;
for(const [line,expected] of [
 ['应急\n{amount} \u202e 晚安','应急 ｛amount｝ 晚安'],['[草稿] 不显示',undefined],
 ['验证码 012345','含敏感信息的消息'],['[图片]','[图片]'],['我在 123456 等你','我在 •••• 等你'],
 ['\n \n',undefined],['x'.repeat(513),undefined],[null,undefined],['今晚要一起看电影吗？🌷','今晚要一起看电影吗？🌷']
])assert.equal(make(line),expected);
const first=input("ready",{recent:true});const next=input("ready",{recent:true,line:"下一条",serial:'4'.repeat(32)});
assert.equal(context.refresh(first).pinned.canvas.nodes[0].text,'周末见');
assert.equal(context.refresh({...first,now:first.now+24*3600000}).pinned.canvas.nodes[0].text,'周末见');
assert.equal(context.refresh(next).pinned.canvas.nodes[0].text,'下一条');
assert(!JSON.stringify(context.refresh(next)).includes('周末见'));
assert(!context.action({...first,action:{id:"unknown"}}).request);
for(const bad of ['','1','a'.repeat(33),{},'A'.repeat(32),null])assert(!context.action({...input('ready',{recent:true,serial:bad}),action:{id:'dismiss'}}).request);
for(const id of ['test','pause','dismiss','resume','privacy'])assert(!context.action({...first,action:{id,lastWrite:{error:"offline"}}}).request);
console.log('PASS '+cases+' plugin states plus controls, text safety, privacy and persistence');
