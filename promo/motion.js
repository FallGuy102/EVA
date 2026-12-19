import {T,DUR,cues as C} from './timeline.js';
const canvas=document.querySelector('canvas'),q=new URLSearchParams(location.search);
const W=canvas.width=+q.get('w')||innerWidth,H=canvas.height=+q.get('h')||innerHeight;
const g=canvas.getContext('2d',{alpha:false}),tau=Math.PI*2,{sin,cos,pow}=Math;
const dim='#92949d',ink='#16171b',white='#fbfbfd',mint='#62efbe',vio='#c6a9ff',amber='#ffce7e';
const clamp=x=>Math.min(1,Math.max(0,x)),mix=(a,b,k)=>a+(b-a)*k;
function E(t,a,b){let u=clamp((t-a)/(b-a));return u*u*u*(10+u*(6*u-15))}
const O=(t,a,b)=>1-pow(1-clamp((t-a)/(b-a)),4);
let time,fg,sub,bg,accent,light;
function wrap(fn){g.save();fn();g.restore()}
function alpha(n,fn){if(n>0)wrap(()=>{g.globalAlpha*=clamp(n);fn()})}
function at(x,y,s,fn){wrap(()=>{g.translate(x,y);g.scale(s,s);fn()})}
function R(x,y,w,h,r,c,line=false,lw=2){g.beginPath();g.roundRect(x,y,w,h,r);if(line){g.strokeStyle=c;g.lineWidth=lw;g.stroke()}else{g.fillStyle=c;g.fill()}}
function circle(x,y,r,c,width=0){g.beginPath();g.arc(x,y,r,0,tau);if(!width){g.fillStyle=c;g.fill()}else{g.strokeStyle=c;g.lineWidth=width;g.stroke()}}
function line(x,y,a,b,w,c){g.beginPath();g.lineWidth=w;g.strokeStyle=c;g.moveTo(x,y);g.lineTo(a,b);g.stroke()}
function txt(s,x,y,size,color=fg,weight=550,align='left',max=1700){g.textBaseline='middle';g.fillStyle=color;g.textAlign=align;g.font=weight+' '+size+'px "Segoe UI","Microsoft YaHei UI",sans-serif';g.letterSpacing=(size>78?-size*.043:0)+'px';g.fillText(s,x,y,max)}
function reveal(s,x,y,z,k,col=fg,a='left',w=1650){wrap(()=>{g.beginPath();g.rect(0,y-z*.65,1920,z*1.35);g.clip();txt(s,x,y+(1-k)*z*1.3,z,col,650,a,w)})}
function grad(x,y,a,b,colors){const c=g.createLinearGradient(x,y,a,b);colors.forEach((v,i)=>c.addColorStop(i/(colors.length-1),v));return c}
function sky(isLight){light=isLight;fg=light?ink:white;sub=light?'#555765':'#b0b0bb';accent=light?'#5840aa':vio;bg=light?'#ededf0':'#101014';g.fillStyle=bg;g.fillRect(0,0,1920,1080);let a=1180+310*sin(time*.45),b=180+130*sin(time*.63),c=g.createRadialGradient(a,b,0,a,b,1320);c.addColorStop(0,light?'#ffffff':'#2a2a33');c.addColorStop(1,bg);g.fillStyle=c;g.fillRect(0,0,1920,1080)}
function brand(x,y,r,t,color=mint,talking=true){
 at(x,y,r/100,()=>{circle(0,0,100,'#19191e');circle(0,0,95,color,4);for(let i=-2;i<=2;i++){let h=[58,36,13][Math.abs(i)]*(talking?(.84+.27*sin(t*9+i*1.9)):1);R(i*28-7,-h,14,h*2,7,white)}})
}
function wave(x,y,w,h,t,c,n=52){for(let j=0;j<n;j++){let v=.11+.89*Math.pow(sin(j/(n-1)*Math.PI),.7)*(.58+.42*sin(j*.44-t*7))*(.67+.33*sin(j*1.295+t*9));R(x+j*w/n,y-v*h/2,w/n*.5,h*v,8,c)}}
function lathe(x,y,r,t,hole=.63){
 at(x,y,r/400,()=>{
 const c=g.createConicGradient(t*.35,0,0);
 ['#4c4e5e','#f3f5ff','#777b8c','#191a22','#a09cad','#e3e1ff','#5b5e69','#161922','#9596aa','#4c4e5e'].forEach((v,i)=>c.addColorStop(i/9,v));
 circle(0,0,400,c);circle(0,0,397,'#ffffffaa',2);
 for(let i=400*hole+3;i<397;i+=3.1)circle(0,0,i,'#11101d44',1.25);
 for(let i=0;i<120;i++){let a=t*.3+i*tau/120,d=i%5?380:365;line(d*cos(a),d*sin(a),389*cos(a),389*sin(a),i%5?1:2.1,'#141422a0')}
 circle(0,0,400*hole,'#111116');circle(0,0,400*hole+1,'#00000066',5);
 circle(0,0,400*hole-7,'#ffffff50',2)
 })
}
function head(i,label){txt('EVA',108,87,38,fg,700);line(215,72,215,104,2,sub);txt(label,248,89,29,sub);txt(String(i).padStart(2,'0')+'   /   09',1812,90,25,sub,500,'right');line(110,980,1810,980,1,light?'#0002':'#fff3');line(110,980,110+1700*time/72,980,3,accent);txt('WINDOWS     /     EVA   1.0',110,1019,21,sub,600);txt('功能演示   ·   模拟界面',1810,1019,22,sub,500,'right')}
function header(a,b,c,t){reveal(a,112,357,95,O(t,0,.91));reveal(b,112,481,95,O(t,.18,1.12),accent);alpha(O(t,.65,1.45),()=>txt(c,118,623,37,sub,500,'left',760))}
function pill(x,y,str,t,w=730){
 let k=O(t,0,.53);alpha(k,()=>at(x,y+(1-k)*23,1,()=>{R(0,-54,w,108,54,'#202126');R(1,-53,w-2,106,53,'#ffffff24',true,1.5);brand(55,0,34,time,vio);txt(str.slice(0,Math.ceil(str.length*clamp(t/1.26))),112,0,38,white,500,'left',w-150)}))
}
function card(x,y,w,h,c='#202126',r=54){wrap(()=>{g.shadowColor='#08081938';g.shadowBlur=62*W/1920;g.shadowOffsetY=31*W/1920;R(x,y,w,h,r,c)});R(x+1,y+1,w-2,h-2,r,'#ffffff30',true,1.5)}
function hit(x,y,t,col=vio){if(t<0||t>1)return;alpha(1-E(t,.05,1),()=>circle(x,y,55+100*O(t,0,1),col,5))}
function tick(x,y,n,c){circle(x,y,24,c);g.lineCap='round';line(x-10,y,x-2,y+8,4,ink);line(x-2,y+8,x+11,y-8,4,ink);g.lineCap='butt'}
function intro(t){
 sky(false);let u=E(t,.16,2.1),v=E(t,5.08,6);let x=mix(960,1402,u)-v*916,sz=mix(810,335,u)+v*9;
 lathe(x,540,sz,t,.69);brand(x,540,sz*.54,t,t<1.1?mint:vio);
 alpha(O(t,1.12,2)*(1-v),()=>{txt('WINDOWS    /    VOICE CONTROL',126,233,31,mint,650);reveal('EVA',102,464,232,O(t,1.13,2.24));reveal('Skydive 的轻量替代',120,688,73,O(t,1.31,2.57));txt('独立开发的 Windows 语音助手',124,812,38,'#cccbd3',500)})
}
function zero(t){
 sky(false);head(1,'本机优先');lathe(486,540,344,t+6,.69);
 alpha(1-E(t,0,.68),()=>brand(486,540,186,t,vio));alpha(O(t,.2,1.09),()=>{txt('0',486,487,250,white,600,'center');txt('云端 Token',486,671,43,mint,550,'center')});
 reveal('本地处理的日常指令',914,285,73,O(t,.05,.97),fg,'left',894);
 ['唤醒与语音转写','打开应用、切换窗口','点击按钮、复用已学规则'].forEach((s,i)=>{const u=O(t,1.35+i*.95,1.98+i*.95);alpha(u,()=>{let y=447+i*120;tick(954,y,1,mint);txt(s,1013+(1-u)*40,y,45);line(928,y+59,1788,y+59,1,'#fff3')})});
 txt('Astra 教学与 Codex 任务另计用量',922,859,34,sub,450)
}
function dictate(t){
 sky(true);head(2,'按名称点击   /   Codex');let u=E(time,C.mic,C.mic+.48),end=E(t,5.51,6.03);
 reveal('在 Codex 里开始听写',960,230,83,O(t,.08,.91),ink,'center');
 pill(666,393,'伊娃，点击语音按钮。',t-.54,588);
 let y=514+90*(1-O(t,.22,1.18));card(248,y,1424,344,'#202125',50);txt('Codex',312,y+73,38,white,640);
 alpha(1-end,()=>txt(u>.5?'正在听写…':'和 Codex 一起工作',313,y+170,44,u>.5?vio:dim,500));alpha(end,()=>txt('把场景里的灯光调暖一点。',313,y+170,45,white,500));
 txt('+',312,y+274,51,white);txt('GPT-6.3 Astra',1151,y+274,30,'#d0d0db',500);
 alpha(u*(1-end),()=>wave(719,y+165,796,113,time,vio,68));
 at(1558,y+267,1-.16*sin(u*Math.PI),()=>{circle(0,0,51,end>.5?white:u>.5?vio:'#393a42');if(end>.5){line(0,-20,0,21,5,ink);line(-18,-1,0,-20,5,ink);line(18,-1,0,-20,5,ink)}else if(u>.5)R(-14,-14,28,28,5,ink);else{R(-8,-24,16,30,8,white);g.beginPath();g.arc(0,0,16,0,Math.PI);g.lineWidth=4;g.strokeStyle=white;g.stroke();line(0,15,0,24,4,white)}});
 hit(1558,y+267,t-2.95,'#ab7bff');alpha(O(t,3.8,4.52),()=>txt('听写结束后，内容留在输入框里，等你发送。',960,925,35,sub,500,'center'))
}
function song(t){
 sky(false);head(3,'按名称点击   /   媒体');reveal('按名称点击按钮',113,364,91,O(t,0,.92));alpha(O(t,.5,1.36),()=>{txt('普通按钮直接点击。',119,532,44,sub,500);txt('发送、删除、付款前先确认。',119,607,44,sub,500)});pill(115,794,'伊娃，点一下网易云的下一首。',t+.03,686);
 const u=E(time,C.skip,C.skip+.74);
 card(1010,181,735,712,'#222329');
 wrap(()=>{g.beginPath();g.roundRect(1020,189,710,560,42);g.clip();for(let i=0;i<2;i++)at(1377+760*(i-u),466,1,()=>{let c=i?'#b9b0ff':'#8de6ca';lathe(0,0,237,t*2,.24);circle(0,0,90,c);circle(0,0,14,ink);circle(0,0,197,'#19192180',45);txt(i?'02    /    POLARIS':'01    /    TIDELINE',0,267,29,c,620,'center')})});
 txt('Ⅱ',1375,814,46,white,750,'center');txt('◀',1190,810,39,white,600,'center');circle(1563,810,49,u>0?vio:'#393a42');txt('▶',1557,810,39,u>0?ink:white,600,'center');line(1579,790,1579,830,5,u>0?ink:white);hit(1563,810,t-2.6)
}
function modes(t){
 sky(true);head(4,'我的模式');reveal('「伊娃，启动开工模式。」',960,225,84,O(t,0,.85),ink,'center');
 let a=E(t,.79,2),b=E(t,1.84,2.94),c=E(t,3.36,4.32);
 for(let i=0;i<2;i++)at(i?mix(770,987,b):mix(378,185,a),343+i*62*(1-b),1,()=>{
 let w=i?751:763;card(0,0,w,395,i?'#262533':'#202425',36);
 for(let n=0;n<3;n++)circle(51+n*28,49,7,n===0?i?vio:mint:'#ffffff4a');
 txt(i?'微信':'浏览器',w-45,51,29,white,570,'right');line(34,92,w-35,92,1,'#fff3');
 if(i){for(let j=0;j<3;j++){circle(72,157+j*81,24,['#a59dc3','#d0b095','#8f9ea9'][j]);R(122,145+j*81,390-j*85,25,12,'#ffffff36')}}else{for(let n=0;n<12;n++){const h=56+136*(.5+.5*sin(n*.7+t));R(58+n*55,338-h,40,h,12,n%3?mint:'#61c9a0')}}});
 alpha(O(t,2.85,3.55),()=>{txt('音量高于 50% 时，调到 30%',199,860,43,ink);R(920,849,635,21,10,'#d0d0d8');R(920,849,635*mix(.68,.3,c),21,10,'#6851ba');txt(Math.round(mix(68,30,c))+'%',1736,856,51,accent,640,'right')})
}
function teach(t){
 sky(false);head(5,'自动学习   /   首次遇到新说法');reveal('Astra 如何教会 EVA',960,230,83,O(t,.02,.83),fg,'center');
 pill(342,400,'伊娃，用谷歌浏览器带我去 Kick 看 xQc。',t-.47,1236);
 const labels=[['01','GPT-6.3 Astra','将口语转成操作指令'],['02','本机校验','核对浏览器、平台、账号'],['03','执行成功','保存同类表达的规则']];
 labels.forEach(([n,title,small],i)=>{
 const s=O(t,1.8+i*1.78,2.52+i*1.78),x=129+i*568,y=552;
 if(i)line(x-69,y+113,x-69+69*s,y+113,4,s>.94?mint:'#585561');
 alpha(s,()=>{let m=i===2?mint:vio;card(x,y+47*(1-s),507,229,'#25262c',34);txt(n,x+35,y+46,27,m,600);txt(title,x+36,y+108,46,white,650);txt(small,x+36,y+181,33,'#bbbcc6',450);if(s>.94)tick(x+448,y+51,1,m)})
 });
 txt('教学使用 Codex 额度。EVA 在本机保存规则，不改动模型权重。',960,883,34,sub,500,'center')
}
function replay(t){
 sky(true);head(6,'本机复用');reveal('再次打开直播间',112,346,90,O(t,0,.94));alpha(O(t,.56,1.45),()=>{txt('EVA 认出了相同的操作，',120,510,47,sub,500);txt('这次直接在本机执行。',120,590,47,sub,500)});
 pill(112,800,'用 Chrome 打开 xQc 的 Kick 直播间。',t+.2,785);
 const p=O(t,.25,1.3),v=E(time,C.reuse,C.reuse+.58);
 at(986,215+(1-p)*150,1,()=>{card(0,0,792,622,'#1c1d21',42);
 R(55,43,680,68,34,'#34353b');txt(v>.3?'kick.com/xqc':'Chrome',94,79,31,white,530);
 alpha(1-v,()=>{txt('本机匹配',396,320,49,vio,560,'center');wave(175,421,451,72,t,vio)});
 alpha(v,()=>{R(46,145,700,400,27,'#111313');for(let j=0;j<21;j++)R(76+j*30,181+sin(t*2+j*.4)*21,17,113+76*cos(t+j*.6),8,'#75eb7855');
 txt('xQc',86,410,110,white,700);txt('KICK    /    频道',91,499,29,mint,600);txt('已打开频道     ·     0 次 Astra 调用',394,580,31,mint,550,'center')})})
}
function handoff(t){
 sky(false);head(7,'Codex   /   项目转交');reveal('继续上次的任务',112,351,90,O(t,.04,.94));alpha(O(t,.57,1.52),()=>{txt('EVA 找到对应的 Codex 会话，',120,510,46,sub,500);txt('等你确认后再转交。',120,590,46,sub,500)});
 pill(114,793,'让 Codex 继续优化游戏里的光照。',t,804);
 let u=E(time,C.pick,C.pick+.52);card(1010,194,740,682,'#25252c');txt('已有会话',1065,269,41,white,630);
 ['游戏原型    ·    场景光照','设计系统    ·    颜色规范','个人主页    ·    作品集'].forEach((a,i)=>{
 let y=343+i*118;
 alpha(O(t,.63+i*.23,1.32+i*.23),()=>{R(1056,y,646,95,24,i===0&&u>.15?'#4d426a':'#303037');txt(a,1091,y+49,34,i===0?white:'#c5c6cf');if(!i&&u>.68)tick(1647,y+48,1,vio)})});
 alpha(O(t,3,3.8),()=>{txt('等待确认',1069,781,32,amber);R(1416,734,283,89,44,white);txt('发到这个会话',1558,780,32,ink,610,'center')})
}
function voice(t){
 sky(false);head(8,'个人唤醒   /   实时字幕');let u=E(time,C.wake-.3,C.wake+.32);
 let col=u>.3?vio:mint;for(let i=0;i<5;i++){let p=((t+i*.53)/2.65)%1;alpha(.42*(1-p),()=>circle(960,364,143+195*p,col,2))}
 brand(960,364,136,time,col);
 const s='嘿，伊娃，截取浏览器窗口。';txt(s.slice(0,Math.ceil(s.length*clamp((t-.97)/3.08))),960,594,66,white,620,'center');
 ['个人唤醒校准','双模型声纹','外放回声消除'].forEach((v,i)=>{let x=380+580*i;alpha(O(t,3+i*.72,3.81+i*.72),()=>{wave(x-151,753,309,73,t+i,i===0?vio:mint,38);txt(v,x,853,42,fg,580,'center')})});
}
function tech(t){
 sky(true);head(9,'本机引擎');let v=E(time,C.idle-.35,C.idle+1.35);
 lathe(490,531,330,-t,.71);brand(490,531,156,t,v<.8?mint:dim,v<.8);
 [['实时字幕与整句识别','Confucius4-R2T2'],['日常意图判断','Qwen3.5  0.8B'],['关麦后自动释放模型','默认 10 分钟']].forEach(([s,v],i)=>{
 let y=284+i*207;alpha(O(t,i*.78,i*.78+.75),()=>{txt(s,961,y,35,sub,500);txt(v,957,y+83,72,i===2?accent:ink,630);if(i<2)line(963,y+148,1789,y+148,1,'#0003')})});
 txt('HaoLive.cpp   /   Q4_K',490,924,32,sub,540,'center')
}
function outro(t){
 sky(false);let u=E(t,.08,1.42);lathe(mix(490,960,u),mix(531,312,u),mix(330,151,u),-6-Math.min(t,4.6)*.6,.72);
 brand(mix(490,960,u),mix(531,312,u),mix(156,91,u),Math.min(t,4),mint,t<3.92);
 reveal('EVA',960,610,185,O(t,.57,1.74),white,'center');
 reveal('Windows 本地语音助手',960,775,59,O(t,1.24,2.2),white,'center');
 alpha(O(t,1.85,2.69),()=>txt('GitHub    /    FallGuy102    /    EVA',960,930,37,mint,560,'center'))
}
const fn=[intro,zero,dictate,song,modes,teach,replay,handoff,voice,tech,outro];
function render(t){
 time=Math.min(70.6,t);const i=fn.findIndex((_,j)=>time<T[j+1]);g.setTransform(W/1920,0,0,H/1080,0,0);g.save();fn[i](time-T[i]);g.restore();
 for(let j=2;j<T.length-1;j++){let d=time-T[j];if(Math.abs(d)<.29){let k=E(d,-.29,.29);let x=mix(-2260,2260,k);wrap(()=>{g.translate(x,0);g.transform(1,0,-.16,1,0,0);g.fillStyle=grad(-100,0,2370,0,['#ceced7','#fafafe','#e5e3fc','#b1aec5']);g.fillRect(-60,0,2380,1080)})}}
}
window.DUR=DUR;window.render=render;await document.fonts.ready;render(0);window.READY=true;

