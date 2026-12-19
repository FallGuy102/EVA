export const BPM=120,DUR=72,FPS=30,b=n=>n/2;
export const T=[0,6,12,20,26,32,40,46,52,60,66,72];
export const SHOTS=['呼唤','归零','听写','下一首','工作模式','教学','复用','转交','校准','休眠','下载'].map((name,i)=>({id:name,t0:T[i],t1:T[i+1]}));
export const HOLDS=[[70.6,72]],DROPS=[];
export const cues={mic:15,skip:22.6,teach:34,check:36,learn:38,reuse:42.5,pick:49,wake:54,idle:63};
