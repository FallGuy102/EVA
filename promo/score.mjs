import fs from 'node:fs';
import {DUR,cues as C,b} from './timeline.js';
import {fileURLToPath} from 'node:url';
process.chdir(fileURLToPath(new URL('.',import.meta.url)));
const SR=48000, N=SR*DUR, P=2*Math.PI, {sin,cos,exp,tanh}=Math;
const bus=()=>[new Float32Array(N),new Float32Array(N)];
const music=bus(),fx=bus(),verb=bus(),mix=bus();
const hz=n=>440*Math.pow(2,(n-69)/12);
let seed=91;
const rand=()=>((seed=Math.imul(seed,1664525)+1013904223>>>0)/4294967296)*2-1;
function play(track,start,duration,pan,send,wave){
 let offset=Math.round(start*SR);
 const l=Math.sqrt(.5-.5*pan),r=Math.sqrt(.5+.5*pan);
 for(let i=0,n=Math.min(N-offset,Math.ceil(duration*SR));i<n;i++){
   const j=i+offset;
   if(j<0)continue;
   const v=wave(i/SR,i)*(Math.min(1,(n-i)/450));
   track[0][j]+=v*l;track[1][j]+=v*r;
   verb[0][j]+=v*l*send;verb[1][j]+=v*r*send
 }
}
function pad(t,n,len,v,p){
 const w=hz(n)*P,j=rand()*P;
 play(music,t,len,p,.33,x=>{
   const a=(1-exp(-4*x))*Math.min(1,(len-x)/1.31);
   const p=w*x+.053*sin(3.1*x+j);
   return a*v*(.59*sin(p)+.31*sin(.997*p+j)+.29*sin(1.002*p)+.11*sin(p*2.001)+.048*sin(3*p+j))*(.84+.16*cos(x*2.45+j))
 })
}
function key(t,n,v,p=.0,len=2.1,soft=false){
 const w=hz(n)*P;
 play(music,t,len,p,.55,x=>{
   const phase=w*x+.16*sin(.7*x),a=(1-exp(-x*(soft?90:450)))*exp(-x*(soft?1.5:2.9));
   return v*a*(.88*sin(phase+.73*exp(-x*16)*sin(2.004*phase))+.17*exp(-x*4.8)*sin(phase*2.001)+.13*exp(-x*8.6)*sin(phase*3.012)+.034*sin(phase*7.019)*exp(-x*28))
 })
}
function bass(t,n,len,v){
 const w=hz(n)*P;
 play(music,t,len,0,.032,x=>{
  const a=(1-exp(-x*75))*Math.min(1,(len-x)/.13);
  return v*a*(.8+.2*exp(-x*5))*tanh(1.11*sin(w*x-.06*exp(-30*x))+.21*sin(2*w*x)+.07*sin(3*w*x))
 })
}
function pulse(t,v){
 play(music,t,.43,0,.034,x=>v*(1-exp(-1600*x))*exp(-x*11.7)*sin(P*(48*x+3.45*(1-exp(-x*46)))) )
}
function hiss(track,t,d,v,p,f=3200,w=2300,shape=0,send=.18){
 let lo=0,bp=0;const k=2*sin(Math.PI*f/SR),q=Math.min(1,w/f);
 play(track,t,d,p,send,(x)=>{
   let y=x/d;lo+=k*bp;let hp=rand()-lo-q*bp;bp+=k*hp;
   return bp*v*(shape===0?exp(-6*y)*(1-exp(-y*90)):shape===1?Math.pow(sin(Math.PI*y),2.6):exp(-12*y))
 })
}
function hat(t,v,p){hiss(music,t,.104,v,p,7800,3850,0,.095);hiss(music,t,.054,v*.26,-p,3900,1120,0,.09)}
function snap(t,v){
 for(let j=0;j<3;j++)hiss(music,t+j*.013,.17,v*(j==2?.87:.42),.2*rand(),1700+j*300,900,0,.45);
 play(music,t,.14,.08,.2,x=>v*.97*sin(182*P*x)*exp(-x*42))
}
function ping(t,n,v,p,d=.42){
 let w=hz(n)*P;
 play(fx,t,d,p,.53,x=>v*(1-exp(-x*730))*exp(-4.4*x/d)*(sin(w*x-.25*exp(-68*x))+.22*sin(1.499*w*x)*exp(-8*x)+.08*sin(4.01*w*x)*exp(-28*x)))
}
function pop(t,v,p=0){
 play(fx,t,.145,p,.17,x=>v*(1-exp(-750*x))*exp(-x*39)*sin(P*(235*x+4.8*(1-exp(-33*x)))));
 hiss(fx,t,.04,.038,p,1900,1200,0)
}
function sweep(t,d,v,p){hiss(fx,t-d*.58,d,v,p,670,418,1,.28);hiss(fx,t-d*.43,d*.86,v*.42,-p,3350,2590,1,.44)}
const voices=[[34,53,57,60,65],[38,53,57,60,64],[41,55,57,60,64],[36,52,55,62,64],[34,53,60,62,69],[33,55,60,64,69],[38,53,57,64,69],[36,52,55,62,67]];
for(let i=0;i<35;i++){
 const t=i*2,[r,...a]=voices[i===34?2:i%8],step=i>=6&&i<23||i>=26&&i<30;
 a.forEach((v,j)=>pad(t+j*.055,v,3.8,.064,j*.4-.6));bass(t,r,step?.52:1.55,step?.19:.124);
 if(step){pulse(t,.31);pulse(t+1.24,.19);bass(t+.79,r+12,.28,.112);snap(t+.505,.072);snap(t+1.52,.083);for(let k=1;k<8;k+=2)hat(t+k*.25,.042,k%4===1?.4:-.4)}
 const notes=[[0,2,1,3],[2,1,3,2],[3,0,1,2],[1,3,2,0]][i%4];
 notes.forEach((v,j)=>{if(!step&&j%2)return;key(t+[0,.375,1,1.625][j],a[v]+(j===2?12:0),.128-j*.012,Math.sin(t+j)*.5,2.1,!step)});
}
for(const t of [6,12,20,26,32,40,46,52,60,66])sweep(t,.78,.052,.25*Math.sin(t));
for(const t of [1.1,7.4,8.35,9.3,...Object.values(C),28,29,30,56,57,58,68]){pop(t,.121,.19);ping(t+.055,77,.064,-.15);ping(t+.17,81,.05,.16)}
// Diffuse stereo reflections. The tails decorrelate using separate comb lengths per channel.
for(let ch=0;ch<2;ch++){
 const wet=new Float32Array(N);
 for(const delay of [1171,1669,2269,2711,3167,3967,4327]){
   const len=delay+ch*173;const buffer=new Float32Array(len);let low=0;
   for(let i=0,j=0;i<N;i++){const y=buffer[j];low+=.51*(y-low);buffer[j]=verb[ch][i]+.17*verb[1-ch][i]+.758*low;wet[i]+=y*.113;if(++j===len)j=0}
 }
 for(let i=0;i<N;i++){let t=i/SR;
   const fade=Math.min(1,t/.16,Math.pow((DUR-t)/1.55,2));
   mix[ch][i]=tanh((music[ch][i]+wet[i]+fx[ch][i])*1.48)*fade;
 }
}
function wav(chans,name){
const data=Buffer.alloc(44+4*N);
data.write('RIFF');data.writeUInt32LE(36+4*N,4);data.write('WAVEfmt ',8);data.writeUInt32LE(16,16);data.writeUInt16LE(1,20);data.writeUInt16LE(2,22);
data.writeUInt32LE(SR,24);data.writeUInt32LE(SR*4,28);data.writeUInt16LE(4,32);data.writeUInt16LE(16,34);data.write('data',36);data.writeUInt32LE(N*4,40);
for(let i=0;i<N;i++)for(let c=0;c<2;c++)data.writeInt16LE(Math.round(32765*Math.max(-1,Math.min(1,chans[c][i]))),44+i*4+c*2);
fs.writeFileSync('audio/'+name+'.wav',data)
}
wav(mix,'master');wav(fx,'fx');wav(music,'score')
