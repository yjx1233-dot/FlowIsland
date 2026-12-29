// Offline artwork source. Requires Node, @napi-rs/canvas 1.2.1 and sharp 0.34.5 only when regenerating.
// Run node tools/make-spider-duo.cjs from the repository root.
// No browser, JS runtime or network dependency in the application.
"use strict";
const fs = require("node:fs");
const {createCanvas,Path2D} = require("@napi-rs/canvas");
const surface=createCanvas(320,320),g=surface.getContext("2d");
const state={scale:.77,swing:.4};
const PI=Math.PI,TAU=2*PI,{sin,cos,sqrt,abs,min,max}=Math;
const clamp=x=>min(1,max(0,x)),ease=x=>{x=clamp(x);return x*x*(3-2*x)},ramp=(x,a,b)=>ease((x-a)/(b-a)),bump=(x,a,b)=>sin(PI*clamp((x-a)/(b-a)))**2;
const dark="#171524",blue="#20324a",black="#101420",scarlet="#ef202d";
function line(path,c,w=1){
  g.strokeStyle=c;g.lineWidth=w;g.stroke(path);
}
function segment(x,y,u,v,c,w=1){
  g.beginPath();g.moveTo(x,y);g.lineTo(u,v);g.lineWidth=w;g.strokeStyle=c;g.stroke();
}
function shape(p,c,stroke,width=.8){
  const f=typeof p==="string"?new Path2D(p):p;
  if(c){g.fillStyle=c;g.fill(f)}
  if(stroke)line(f,stroke,width);
  return f;
}
function oval(x,y,rx,ry,fill,stroke,w=.65,rot=0){
  const p=new Path2D();p.ellipse(x,y,rx,ry,rot,0,TAU);return shape(p,fill,stroke,w);
}
function stops(grad,pairs){for(const [k,v] of pairs)grad.addColorStop(k,v);return grad}
const linear=(x,y,u,v,a,b,c)=>stops(g.createLinearGradient(x,y,u,v),[[0,a],[.5,b],[1,c]]);
function ball(x,y,r,red=true){
  return stops(g.createRadialGradient(x-r*.38,y-r*.57,0,x-r*.17,y-r*.28,r*1.28),red?
    [[0,"#ff7773"],[.25,"#ff3946"],[.58,"#e5172b"],[.84,"#af0a1c"],[1,"#620d19"]]:
    [[0,"#697c94"],[.34,"#354c68"],[.8,"#182438"],[1,"#0e1422"]]);
}
function lens(side,blink){
  g.save();g.scale(side,1);g.translate(0,5.5);g.scale(1,1-.78*blink);g.translate(0,-5.5);
  shape("M1.1 4.1 Q5.4 .1 13.9 -2.9 Q16.1 1.7 14 7.1 Q11.5 13 7.4 11.7 Q3.2 10.1 1.1 4.1Z",linear(5,-2,14,10,"#273049","#090d16","#151824"),"#15131d",.55);
  shape("M3.5 4.85 Q7 1.95 12.8 -.25 Q13.5 2.8 12 6.15 Q10.45 10.1 7.7 9.3 Q5.3 8.6 3.5 4.85Z",linear(6,0,10,10,"#fff","#f5fbff","#adbdce"),"#000e21",.38);
  shape("M5.2 4.7Q8.9 2.2 12.1 1Q11.8 3.7 10.9 5Q8 4.4 5.2 4.7Z","#ffffffba");
  shape("M3.7 9Q8.9 14.7 13.2 9",null,"#ff6c6377",.44);
  g.restore();
}
function head(x,y,tilt,yaw,t,doze=0){
  g.save();g.translate(x,y);g.rotate(tilt);
  const mask=shape("M0 -16.7 C10 -16.7 17.2 -10.4 17.2 -.2 C17.2 9.5 10 16.4 0 16.6 C-10 16.4 -17.2 9.5 -17.2 -.2 C-17.2 -10.4 -10 -16.7 0 -16.7Z",ball(0,0,17.8),"#590d1c",.86);
  g.save();g.clip(mask);g.translate(yaw*3,.2);
  g.save();g.translate(0,4.15);g.scale(1,.97);
  const strands=13;
  for(let j=0;j<strands;j++){
    const a=-PI/2+TAU*j/strands,b=a+TAU/strands;
    const ray=new Path2D();ray.moveTo(0,0);ray.quadraticCurveTo(12*cos(a),12*sin(a),25*cos(a)-yaw*2,24*sin(a));line(ray,"#540d216e",.43);
    for(const r of [3.6,7.8,12.2,16.4,20]){
      const s=new Path2D();s.moveTo(r*cos(a),r*sin(a));s.quadraticCurveTo(r*.84*cos((a+b)/2),r*.84*sin((a+b)/2),r*cos(b),r*sin(b));line(s,"#630b2163",.38);
    }
  }
  g.restore();
  const blink=max(doze,bump(t%4,2.28,2.46),bump(t%8,5.15,5.31));
  g.translate(0,.35);lens(-1,blink);lens(1,blink);
  g.restore();
  shape("M-13.5 -8 Q-8.1 -17.5 4.9 -15.3",null,"#ffb2a178",.87);
  shape("M-15.4 -4.5 Q-17 4 -11.2 10",null,"#ff715d99",.62);
  g.restore();
}
function bone(x,y,u,v,w,red,web=false){
  g.save();g.translate(x,y);g.rotate(Math.atan2(v-y,u-x));const l=Math.hypot(v-y,u-x);
  segment(0,0,l,0,dark,w+1.15);
  const f=red?linear(0,-w/2,0,w/2,"#ff6061","#df1524","#801422"):linear(0,-w/2,0,w/2,"#53677c","#273a52","#0f1d32");
  segment(0,0,l,0,f,w);
  if(web){
    for(let a=l*.2;a<=l*.95;a+=2.55)shape("M"+a+" "+(-w*.44)+" q1.6 "+(w*.44)+" 0 "+(w*.88),null,"#5c1521a6",.5);
    segment(0,0,l,0,"#75111c90",.46);
  }
  g.restore();
}
function hand(x,y,side,grip=0,angle=0){
  g.save();g.translate(x,y);g.rotate(angle);g.scale(side,1);
  if(grip>0){
    g.save();g.globalAlpha*=grip;
    oval(0,.3,3.85,2.05,ball(0,0,3.8),dark,.67);
    for(let i=0;i<3;i++)segment(-2+i*1.95,.4,-2.8+i*2.45,1.87,"#590e1d",.55);
    g.restore();
  }
  if(grip<1){
    g.globalAlpha*=1-grip;
    oval(0,0,2.95,2.62,ball(0,0,3.1),dark,.75);
    bone(.5,-.7,3,-2.25,1.38,true);
    bone(.9,.4,3.3,1.4,1.25,true);
  }
  g.restore();
}
function leg(s,foot,knee){
  bone(s*3,0,knee[0],knee[1],7.1,false);
  bone(knee[0],knee[1],foot[0],foot[1]-2.3,5.45,true,true);
  oval(foot[0]+s*1.1,foot[1]-1.45,4.9,2.25,ball(foot[0],foot[1]-1.3,4.3),dark,.8);
  segment(foot[0]-2.8,foot[1]+.35,foot[0]+3.3,foot[1]+.35,"#4c1220",.65);
}
function arm(s,target,grip=0,twist=0){
  const [hx,hy]=target,dx=hx-s*5,dy=hy+9;
  const d=max(.1,Math.hypot(dx,dy)),bend=6.8*(1-ease((d-7)/12));
  const ex=s*5+.48*dx+s*dy/d*bend,ey=-9+.48*dy-s*dx/d*bend;
  bone(s*5,-9,ex,ey,5.15,false);
  bone(ex,ey,hx,hy,4.55,true,true);
  hand(hx,hy,s,grip,twist);
}
function body(){
  oval(0,-.4,6.4,4.3,ball(0,0,7,false),dark,.72);
  shape("M-5 1L-7.2 -10Q-7.4 -14 0 -14Q7.4 -14 7.2 -10L5 1Q0 3 -5 1Z",ball(0,-8,9),dark,.78);
  for(let s of [-1,1]){
    shape("M"+(s*6.7)+" -9L"+(s*3.3)+" -5L"+(s*4.4)+" -.8L"+(s*5.6)+" -.4Z",blue);
    for(let i=0;i<3;i++)shape("M0 -6L"+s*2.2+" "+(-8+i*1.6)+"l"+s+" "+(-1.4+i*1.55),null,black,.58);
  }
  oval(0,-5.85,1.02,1.94,black);oval(0,-8,.79,.78,black);
}
function silk(x,y,u,v,bend,w=1){
  const s=new Path2D();s.moveTo(x,y);s.quadraticCurveTo((x+u)/2+bend,(y+v)/2,u,v);
  line(s,"#394a67bd",w+1.25);line(s,"#f2fbff",w);
}
function spark(x,y,r,alpha=1){
  g.save();g.translate(x,y);g.globalAlpha=alpha;g.scale(r,r);
  shape("M0 -1Q.05 -.08 .78 0Q.05 .08 0 1Q-.05 .08 -.78 0Q-.05 -.08 0 -1Z","#ffcc68","#cb6c2480",.07);g.restore();
}
const mix=(a,b,t)=>a+(b-a)*t;
const blend=(a,b,t)=>[mix(a[0],b[0],t),mix(a[1],b[1],t)];
const hold=(t,a,b,c,d)=>ramp(t,a,b)-ramp(t,c,d);
const phase=(t,a,b)=>clamp((t-a)/(b-a));
const cycle=(t,n,offset=0)=>sin(t*TAU/n+offset);
function toLocal(x,y,a,z,X,Y){
  return [((X-x)*cos(a)+(Y-y)*sin(a))/z,((Y-y)*cos(a)-(X-x)*sin(a))/z];
}
function burst(x,y,p,size,color){
  if(p<=0||p>=1)return;
  g.save();g.translate(x,y);g.globalAlpha=1-ease(p);
  const d=size*(1-(1-p)**2);
  for(let i=0;i<7;i++){
    const a=i*TAU/7+.3;
    segment(cos(a)*d*.64,sin(a)*d*.64,cos(a)*d,sin(a)*d,color,1.6-p);
  }
  spark(0,0,6*(1-p));g.restore();
}
function strand(from,to,amount,slack=0){
  if(amount<.001)return;
  const [x,y]=from,[u,v]=blend(from,to,amount);
  const l=new Path2D();l.moveTo(x,y);
  l.quadraticCurveTo((x+u)/2,(y+v)/2+slack,u,v);
  line(l,"#2c466a9e",2.3);line(l,"#f6fbff",1.08);
  if(amount>.95){
    g.save();g.globalAlpha=ramp(amount,.95,1);
    for(const s of [-1,1])silk(mix(x,u,.9),mix(y,v,.9),u+s*4,v,s*.8,.68);
    g.restore();
  }else oval(u,v,1.45,1.45,"#effbff","#334962",.5);
}
function flight(p){
  // Join the ballistic arc to zero toe/foot velocity at contact.
  const d=min(p,1-p),edge=.077;
  if(d>=edge)return 4*d*(1-d);
  const u=d/edge;
  return 4*edge*u*u*(2-edge-u);
}
const R=24;
function fight(v){
  const {m,p,i,dir,f}=v,z=state.scale,side=f*dir;
  const t=p*m.duration,exit=m.duration-.63;
  const inStep=ramp(t,0,m.approach),outStep=ramp(t,exit,m.duration);
  const ready=hold(t,0,m.approach*.74,exit+.12,m.duration);
  const center=50+m.mid,base=center-side*42*z;
  v.x=mix(mix(50+m.start,base,inStep),50+m.end,outStep);
  v.guard=ready;v.punch=0;v.block=0;v.castWeb=0;v.sweep=0;
  v.coil=.23*ready;v.tilt=dir*.065*ready;
  v.run=bump(t,0,m.approach);
  v.walk=.6*v.run;
  v.step=TAU*max(1,Math.round(abs(base-50-m.start)/34))*inStep;
  if(t>=exit){
    const air=flight(phase(t,exit+.045,exit+.544));
    if(i===m.flip){
      v.h=41*air;v.tuck=hold(t,exit+.067,exit+.181,exit+.392,exit+.533);
      v.spin=-dir*TAU*ramp(t,exit+.083,exit+.496);v.guard*=1-v.tuck;
    }else{
      v.h=12*air;v.fly=air;v.tilt-=dir*.27*air;
    }
    v.hit=bump(t,exit+.509,m.duration);
    return v;
  }
  const beat=m.beats.find(b=>t>=b.start&&t<b.start+b.sec);
  if(!beat)return v;
  const u=(t-beat.start)/beat.sec,move=beat.move,attack=i===beat.attacker;
  const prep=bump(u,0,.34),thrust=hold(u,.18,.455,.51,.89);
  const recoil=bump(u,.455,.87),guard=hold(u,.19,.42,.56,.92);
  v.beat=beat;v.u=u;v.attack=attack;
  if(attack){
    v.coil+=.67*prep;
    v.tilt+=dir*(-.32*prep+.115*thrust);
    let reach=14*thrust-6*prep;
    if(move==="web"){
      v.castWeb=hold(u,.07,.26,.63,.88);
      reach=4*thrust-10*recoil;
      v.tilt-=dir*.51*recoil;
    }else if(move==="kick"||move==="sweep"){
      v.kick=thrust;v.guard*=1-thrust;
      v.sweep=move==="sweep"?thrust:0;
      v.h=(move==="kick"?8.7:3)*z*flight(phase(u,.22,.83));
      v.tilt-=dir*(move==="kick"?.58:.38)*thrust;
      v.hit=bump(u,.80,1);reach=(move==="kick"?18:29)*thrust-6*prep;
    }else{
      v.punch=thrust;v.upper=move==="riposte"?thrust:0;
      v.h=6*z*v.upper;
      reach=(move==="evade"?31:move==="jab"?18.4:16)*thrust-6*prep;
    }
    v.x+=side*reach*z;
  }else{
    if(move==="web"){
      v.block=guard;v.x+=side*(21*recoil-4*guard)*z;
      v.tilt+=dir*(.32*recoil-.23*guard);
      v.h=6*recoil*z;
    }else if(move==="sweep"){
      const jump=flight(phase(u,.13,.86));
      v.h=38*z*jump;v.tuck=guard;v.guard*=1-guard;
      v.tilt-=dir*.43*jump;v.hit=bump(u,.84,1);v.coil+=.6*bump(u,0,.18);
      v.x-=side*8*jump*z;
    }else if(move==="evade"){
      v.tilt-=dir*.93*guard;v.x-=side*11*guard*z;
      v.coil+=.58*guard;v.block=.53*guard;
    }else{
      v.x+=side*(20*thrust-7*recoil)*z;
      v.tilt-=dir*(.13*guard+.42*recoil);
      v.coil+=.55*recoil;v.block=guard;
      v.high=(move==="kick"||move==="riposte")?guard:0;
    }
  }
  return v;
}
function sample(m,i,t){
  const f=1,kind=m.kind,p=clamp(t/m.duration);
  const swingClock=TAU*p*m.beats;
  const open=hold(p,0,.22,.75,1);
  const airTime=phase(p,.12,.87);
  const d=m.end-m.start;
  const move=q=>{v.x=50+m.start+d*q};
  const v={i,m,t,p,f,kind,angle:f===1?0:PI,x:50+m.start,y:136-f*R,dir:Math.sign(m.end-m.start)*f||m.edge*f||m.side||1,
    h:0,spin:0,tilt:0,run:0,step:0,feet:0,walk:0,fly:0,tuck:0,star:0,kick:0,drop:0,coil:0,launch:0,hit:0,turn:0,web:0,greet:0,palm:0,hide:0,prop:0,catchBall:0,rest:0,breakdance:0};
  if(kind==="duel"){v.dir=m.side;return fight(v)}
  if(kind==="vault"||kind==="low"){
    const a=ease(airTime);
    move(a);
    if(kind==="vault"){
      const arc=flight(airTime);
      v.h=53*arc;v.tuck=hold(p,.13,.33,.66,.87);
      v.spin=v.dir*TAU*ramp(airTime,.1,.9);
      v.coil=bump(p,0,.16);v.hit=bump(p,.85,1);
    }else{
      v.walk=open;v.run=open;v.step=PI*6*a;
      v.hide=hold(p,.1,.31,.68,.91);
    }
    return v;
  }
  if(kind==="selfie"){
    const near=hold(p,.015,.31,.76,.989);
    const dx=m.mid-m.start-24*Math.sign(m.mid-m.start);
    v.x+=dx*near;
    v.run=max(bump(p,.01,.31),bump(p,.76,.995));
    v.walk=v.run*.75;v.step=near*4*PI;
    v.photo=hold(p,.27,.42,.69,.81);
    v.tilt=v.dir*.22*v.photo;
    v.greet=v.photo;
    return v;
  }
  if(kind==="pull"){
    const grip=hold(p,.025,.21,.72,.83);
    const wave=sin(TAU*2.6*p)*grip;
    const side=m.lead?1:-1;
    v.catchBall=grip;v.tilt=v.dir*grip*(-.23+.29*wave*side);
    v.coil=grip*(.55+.35*side*wave);
    v.x+=8*wave;
    v.h=17*flight(phase(p,.72,.975));
    v.star=bump(p,.71,.975);
    return v;
  }
  if(kind==="pass"){
    v.catchBall=hold(p,.02,.16,.86,.99);
    v.tilt=v.dir*(.14*sin(4*PI*p)*(m.lead?1:-1))*open;
    return v;
  }
  if(kind==="freeze"||kind==="windmill"){
    v.breakdance=hold(p,.18,.32,.63,.83);
    const a=ramp(p,.09,.34),b=ramp(p,.67,.925);
    v.spin=v.dir*PI*(a+(kind==="windmill"?-b:b));
    v.h=(13.15*state.scale+1.8)*v.breakdance+22*(bump(p,.09,.34)+bump(p,.67,.925));
    v.tilt=.12*sin(swingClock)*v.breakdance;
    v.coil=bump(p,0,.14);v.hit=bump(p,.87,1);
    v.star=hold(p,.095,.23,.82,.94);return v;
  }
  if(kind==="juggle"||kind==="orbit"||kind==="camera"||kind==="duck"){
    v.prop=open;
    v.tilt=(kind==="camera" ? .22:kind==="duck" ? .31:.12)*sin(2*PI*p)*open;
    if(kind==="duck")v.hide=hold(p,.05,.28,.66,.99)*(.88+.12*cos(PI*4*p));
    return v;
  }
  if(kind==="nap"){
    const turn=hold(p,.095,.32,.7,.938);
    v.rest=turn;
    v.h=49*hold(p,.018,.25,.791,.984)+1.73*sin(4*PI*p)*open;
    v.spin=PI*turn;
    v.tilt=-.42*turn+.13*sin(PI*4*p)*turn;
    v.tuck=hold(p,.06,.24,.772,.96);
    return v;
  }
  if(kind==="pendulum"||kind==="bungee"){
    const a=hold(p,0,.21,.79,1);
    const sway=kind==="pendulum"?sin(swingClock+m.offset):.24*sin(PI*4*p);
    v.drop=a;
    v.h=(kind==="pendulum"?43-12*sway*sway:42-11*sin(swingClock)*Math.exp(-p)*1.15)*a;
    const side=kind==="pendulum"?25:19;
    v.x+=sway*side*a;
    v.tilt=-.68*sway*a*state.swing;
    v.greet=.87*a*(.5+.5*cos(swingClock));
    return v;
  }
  if(kind==="hangwalk"){
    const n=max(2,min(5,Math.round(abs(d)/53)));
    const walk=ease(p)*n;
    const step=walk%1;
    v.handOver=walk;
    v.h=open*(28+9*sin(PI*step)**2);v.drop=open;
    v.tilt=.37*v.dir*sin(PI*2*walk)*open;v.greet=open;
    move(walk/n);
    return v;
  }
  if(kind==="hops"){
    const n=m.beats===4&&m.duration>1.86?3:2;
    const k=min(n-1,Math.floor(n*p)),u=n*p-k;
    const high=k===n-1;
    const air=flight(phase(u,.12,.87));
    move((k+ease(phase(u,.056,.93)))/n);
    v.h=(high?35:13+6*k)*air*m.power;
    v.star=high?air:0;v.kick=high?0:air;
    v.tilt=v.dir*air*(k%2===0 ? .28:-.26);
    v.coil=bump(u,0,.17);v.hit=bump(u,.82,1);
    return v;
  }
  if(kind==="feint"||kind==="skid"||kind==="dash"||kind==="dart"){
    const q=kind==="feint" ? .34*ramp(p,0,.29)-.25*ramp(p,.29,.49)+.91*ramp(p,.48,1):
       kind==="skid" ? .77*ramp(p,.01,.52)+.23*ramp(p,.37,.98):ramp(p,.08,.95);
    move(q);v.run=hold(p,.01,.21,.81,.995);
    v.walk=v.run*(kind==="skid" ? .83:.53);
    v.step=PI*2*max(2,Math.round(abs(d)/46))*q;
    v.tilt=v.dir*v.run*(kind==="skid" ? .45*cos(PI*p):.31);
    v.coil=kind==="feint"?bump(p,.25,.53):bump(p,0,.21);
    if(kind==="dart"){v.web=hold(p,.01,.16,.55,.77);v.fly=hold(p,.18,.31,.63,.91);v.h=14*flight(phase(p,.14,.91))}
    return v;
  }
  if(m.start===m.end)return v;
  const traverse=(q)=>q*q*(3-2*q);
  let progress=traverse(p);
  if(["scuttle","creep","run","skate"].includes(kind)){
    const steps=2*max(2,Math.round(abs(d)/(kind==="creep"?36:46)));
    v.step=PI*steps*progress;
    v.run=hold(p,0,.16,.85,1);
    v.walk=v.run*(kind==="creep"?1:kind==="skate" ? .28:.74);
    v.tilt=(kind==="skate" ? .32:.12)*v.dir*v.run;
    v.web=kind==="skate"?hold(p,.03,.23,.68,.93):0;
  }else if(["swing","zip","glide"].includes(kind)){
    const width=min(abs(d)*.49,74);
    const height=(kind==="zip"?26:kind==="glide"?37:48)*m.power;
    const swing=sin(PI*p);
    progress=(1-cos(PI*p))*.5;
    v.drop=hold(p,.015,.26,.76,.995);
    v.h=height*swing*swing;
    v.tilt=v.dir*Math.atan2((progress-.5)*width*1.6,15+v.h)*v.drop*.81*state.swing;
    v.launch=bump(p,0,.25);
    v.hit=bump(p,.79,1);
    v.greet=kind==="glide"?bump(p,.12,.94):0;
    v.web=hold(p,.32,.49,.88,.985);
  }else{
    const take=kind==="reel" ? .245:.142,land=.842;
    const a=phase(p,take,land);
    const air=flight(a);
    const thrust=hold(p,.01,take-.049,take-.025,take+.053);
    v.hit=hold(p,land-.03,land+.049,land+.07,1);
    v.coil=thrust;v.launch=bump(p,take-.03,take+.16);
    const stretch=hold(a,0,.28,.68,1);
    const heights={roll:49,tumble:47,bound:27,reel:35,spring:42,kick:39,leap:44};
    v.h=air*(heights[kind]||38)*m.power;
    progress=ease(phase(p,take-.075,land+.083));
    progress+=(-thrust*.014+v.hit*.013);
    if(kind==="roll"||kind==="tumble"){
      v.spin=v.dir*(kind==="roll"?1:-1)*TAU*ramp(a,.042,.948);
      v.tuck=stretch;
    }else if(kind==="kick")v.kick=stretch;
    else if(kind==="spring"||kind==="leap")v.star=stretch;
    else v.fly=stretch;
    v.tilt=air*v.dir*(kind==="reel" ? .48:kind==="leap"?-.36:.18);
    if(kind==="reel")v.web=hold(p,.035,.191,.64,.875);
  }
  v.x=50+mix(m.start,m.end,progress);
  return v;
}
function pose(v){
  const {m,t,p,i,kind,x,y,angle,dir}=v;
  const z=state.scale;
  const clock=t+i*1.745;
  const breath=cycle(clock,2.78);
  const reach=kind==="reach"?bump(p,0,1):0;
  const nod=kind==="nod"?bump(p,0,1):0;
  const salute=kind==="salute"?hold(p,0,.26,.79,1):0;
  const look=kind==="look"?bump(p,.01,.99):0;
  const cast=kind==="web"?hold(p,.04,.34,.68,.96):0;
  const stage=sin(v.step)*v.run;
  const height=9.0+.56*breath-26.1*v.hide+v.h/z+v.launch*2.1+1.2*salute-3.2*v.coil-2.96*v.hit-1.42*v.walk+.98*abs(stage);
  const rot=v.tilt+v.spin;
  const ox=-10*sin(rot),oy=-height+10*(cos(rot)-1);
  const X=x+z*(ox*cos(angle)-oy*sin(angle)),Y=y+z*(ox*sin(angle)+oy*cos(angle));
  const a=angle+rot;
  const world=([u,b])=>[X+z*(cos(a)*u-sin(a)*b),Y+z*(sin(a)*u+cos(a)*b)];
  const aim=dir*(v.run*.56+v.fly*.62+v.kick*.34+v.palm*.74+v.web*.54);
  const gaze=v.hide*.91*sin(p*PI*3.25)+v.catchBall*dir*.7+.28*cycle(clock,3.74)+aim-.72*look+.3*salute+dir*(v.guard||0)*.82;
  const bob=.45*cycle(clock,2.78,-.54)+v.coil*1.65+v.hit*1.8+v.tuck*1.9+abs(stage)*1.08+nod*1.8;
  const hx=.68+gaze*2.55+stage*.44;
  const hy=-23.1+bob+.79*reach;
  const tilt=.07+.11*cycle(clock,3.65)+.18*gaze-.27*salute-.22*look+m.style*.12*bump(p,0,1);
  const ground=height-.86;
  const mask=world([hx,hy]);
  function sag(u){
    const nominal=x+z*u*cos(angle);
    let extension=0;
    if(!m.edge)extension=max(0,50-nominal,nominal-554);
    else {
      const theta=abs(Math.atan2(sin(angle),cos(angle)));
      const half=min(theta,PI-theta);
      const exits=(cos(angle)>0?1:-1)*m.edge*u<0;
      extension=exits?min(abs(u*z),half*24):abs(z*u);
    }
    return (24-sqrt(max(1,576-min(23.6,extension)**2)))/z;
  }
  const lift=max(v.drop,v.star,v.kick,v.tuck,v.fly);
  const feet=[],knees=[],hands=[],grips=[],twist=[];
  for(const s of [-1,1]){
    const j=s>0?1:0;
    const run=v.run;
    const stride=sin(v.step+(j?PI:0));
    const up=max(0,-cos(v.step+(j?PI:0)))*run;
    const du=dir*stride*run*(m.edge?3.6:6);
    const fx=s*(11.6+v.hit*2.6+v.coil*.98-1.95*v.walk-2.15*v.palm)+du;
    let foot=[fx,ground+sag(fx)-up*6.1];
    foot=blend(foot,[s*5.6,3.6+s*1.9],v.tuck);
    foot=blend(foot,s===dir?[20.3*s,-3.5]:[4*s,5.8],v.kick);
    foot=blend(foot,s===dir?[3*s,6]:[16*s,10],v.fly);
    foot=blend(foot,[s*16.2,9.3+2.6*s*m.style],v.star);
    foot=blend(foot,[s*(2.25+v.greet*4.6),10.1],v.drop);
    // Counter-rotate grounded feet when the torso leans.
    if(!v.h&&!m.edge&&(v.run||kind==="duel"&&!v.kick)){
      foot=toLocal(X,Y,a,z,x+fx*z*cos(angle),y+(.78+up*6.1-sag(fx))*z*cos(angle));
    }
    if(v.breakdance)foot=blend(foot,[s*(13+5*sin(p*20+s)),10+s*5*cos(p*25)],v.breakdance);
    if(v.rest)foot=blend(foot,[s*13,-2.6+sin(clock*6+s)*2],v.rest);
    if(v.sweep&&s===dir)foot=blend(foot,[s*21,10],v.sweep);
    feet.push(foot);
    const knee=[s*(11.6+1.6*v.hit+1.3*v.coil+v.tuck+v.drop*1.2)+du*.45,
      -1.65+v.drop*(4.6+s*1.24*cycle(clock,1.8))-2.5*v.tuck-up*2.75+v.palm*1.5];
    if(s===dir){knee[0]+=v.kick*s*1.7;knee[1]+=v.kick*1.8}
    knees.push(knee);
    let hand=s===-1?[-16.4+.74*breath,-5+1.3*cycle(clock,2.78)]:[6.45,6.65+.54*breath];
    let grip=s===1?1:0;
    const stance=max(v.walk,v.coil,v.hit);
    const handX=s*9.6-du;
    const floor=[handX,ground-1.65+sag(handX)-(run-up)*5.5];
    hand=blend(hand,floor,stance);
    grip=mix(grip,1,stance);
    hand=blend(hand,[s*9.7,.5],v.tuck);
    hand=blend(hand,[s*20,-8.4+s*5*m.style],v.star);
    hand=blend(hand,s===dir?[s*20.6,-9]:[s*17,1],v.fly);
    hand=blend(hand,[s*16.9,s===dir ? .7:-12.1],v.kick);
    hand=blend(hand,[s*(15.8+v.greet*4),-3.2+4.7*s*cycle(clock,1.9)],v.drop);
    const pointing=s===dir?v.web:0;
    hand=blend(hand,[s*20,-5+2.1*sin(PI*p*3)],pointing);
    hand=blend(hand,[s*18.2,-7.5+s*4],reach);
    hand=blend(hand,[s*(18.8+2.4*sin(p*16)),-12+4.85*cos(p*16)],salute*(s===-1?1:.12));
    if(cast>0&&s===dir)hand=blend(hand,[s*22,-7],cast);
    if(v.palm&&s===dir){
      const center=m.edge===1?554:50;
      hand=blend(hand,toLocal(X,Y,a,z,center+m.edge*26,136-m.face*1.7),v.palm);
    }
    if(kind==="hangwalk")hand=blend(hand,[s*(14+3*sin(v.handOver*PI+s)),3+4*s*cos(v.handOver*PI)],v.drop);
    if(v.photo)hand=blend(hand,[s*19,s!==dir?-14+2.9*cos(27*p):1],v.photo);
    if(kind==="camera")hand=blend(hand,[s*10,-10.6],v.prop);
    if(kind==="juggle")hand=blend(hand,[s*19,-6.6+s*3*sin(p*TAU*3.8)],v.prop);
    if(kind==="orbit"&&s===dir)hand=blend(hand,[s*18,-9.4+sin(p*TAU*3)*3],v.prop);
    if(v.rest)hand=blend(hand,[s*14,-15],v.rest);
    if(v.catchBall&&s===dir)hand=blend(hand,[s*21,-9+3*cos(p*4*PI)],v.catchBall);
    if(v.hide)hand=blend(hand,[s*18.5,ground-1.9],v.hide);
    grip*=1-clamp(max(lift,pointing,reach,cast,v.palm,v.prop,v.catchBall,v.photo||0)*1.45);
    if(v.guard){
      const reach=s===dir;
      hand=blend(hand,reach?[s*16,-8]:[s*11,-4],v.guard);
      if(reach){
        hand=blend(hand,[s*22,-10-4*(v.upper||0)],v.punch);
        hand=blend(hand,[s*19,-10-5*(v.high||0)],v.block);
        hand=blend(hand,[s*22,-6],v.castWeb);
      }else hand=blend(hand,[-s*8,-8],v.block);
      grip=mix(grip,1-v.castWeb,v.guard);
    }
    hands.push(hand);grips.push(grip);twist.push(.45*stage+salute*.73*sin(p*16)+dir*v.palm*.64);
  }
  const layers={...v,X,Y,a,z,world,mask,feet,knees,hands,grips,twist,hx,hy,tilt,gaze,clock,cast};
  return layers;
}
function filament(v){
  const {m,x,y,z,world,p,kind}=v;
  if(kind==="nap"){
    const amt=hold(p,.01,.152,.867,.99);
    const mid=world([0,2]);
    for(const s of [-1,1]){
      const pin=[max(42,min(562,x+s*37)),112];
      strand(mid,pin,amt,-amt*21);
      strand(world([s*5,1]),pin,amt,-amt*8);
    }
  }
  if(kind==="hangwalk"){
    for(let j=0;j<2;j++){
      const pos=v.handOver;
      const total=max(2,min(5,Math.round(abs(m.end-m.start)/53)));
      const k=Math.floor((pos+1-j)/2)*2+j;
      const u=clamp(k/total);
      const strength=v.drop*hold(pos-k,-1,-.59,.58,1);
      strand(world(v.hands[j]),[50+mix(m.start,m.end,u),112],strength,2.3);
    }
  }
  if(kind==="dash"||kind==="dart"||kind==="skid"){
    g.save();g.translate(x,y);g.rotate(v.angle);g.scale(-v.dir,1);
    g.globalAlpha=hold(p,.14,.34,.62,.87)*.77;
    for(let j=0;j<4;j++){
      const L=14+9*sin(p*14+j);
      const u=17+6*cos(j+p*11);
      segment(u,-8-j*6,u+L,-8-j*6,"#8dc5de",1.7-j*.2);
    }
    g.restore();
  }
}
function orb(x,y,r,blue){
  g.save();
  g.translate(x,y);
  const c=blue?"#08cdd6":"#ff9b35";
  g.shadowColor=c;g.shadowBlur=5;
  oval(0,0,r,r,linear(0,-r,0,r,"#fff",c,blue?"#046b98":"#c44413"),"#fff",.69);
  g.shadowBlur=0;
  oval(-.24*r,-.38*r,.29*r,.24*r,"#fff");
  g.restore();
}
function accents(v){
  const {kind,p,m,world,clock,prop,mask}=v;
  if(kind==="camera"&&prop>.01){
    g.save();g.translate(...world([0,-10.6]));g.rotate(v.a);
    g.scale(prop,prop);
    const caseP=new Path2D();caseP.roundRect(-10,-5.2,20,11,2.4);
    shape(caseP,"#222d45","#aecfe1",1);
    g.fillStyle="#68778e";g.fillRect(-4,-7,9,2.2);
    oval(0,0,4.9,4.9,"#7891ac","#162039",.8);
    oval(0,0,3.55,3.55,linear(-3,-3,3,3,"#72f4ff","#0a2f63","#091128"));
    oval(-1,-1.25,1,1,"#fff");
    g.fillStyle="#ffc579";g.fillRect(5.7,-3,2.75,1.7);
    const snap=bump(p,.4,.495)+bump(p,.61,.68);
    if(snap>.005)spark(7,-5,12*snap);
    g.restore();
  }
  if(kind==="juggle"&&prop>.01){
    for(let j=0;j<3;j++){
      const progress=p*3.8+j/3;
      const u=progress%1,side=Math.floor(progress)%2?1:-1;
      const point=world([side*21*(u*2-1),-8-56*4*u*(1-u)]);
      orb(...point,3.3*prop,j!==1);
    }
  }
  if(kind==="orbit"&&prop>.01){
    const a=m.offset+p*TAU*(m.beats-.5);
    const s=v.dir,point=world([s*(27+10*cos(a)*prop),-16+14*sin(a)*prop]);
    const grip=world(v.hands[s===1?1:0]);
    strand(grip,point,prop*.91,1);
    orb(...point,4.35*prop,true);
  }
  if(kind==="nap"&&v.rest>.96){
    const k=hold(p,.32,.395,.63,.71);
    g.save();g.globalAlpha=k;g.textAlign="center";
    for(let j=0;j<3;j++){
      const u=(p*2.2+j/3)%1;
      g.font="700 "+(8+u*5)+"px Segoe UI";
      g.fillStyle="#6b9dd8";g.fillText("z",mask[0]+22+u*10,mask[1]+1-u*18);
    }
    g.restore();
  }
  if(kind==="duck"&&v.hide>.48){
    const k=bump(p,.265,.65);
    for(let n=0;n<3;n++){
      const xx=mask[0]+20+n*4;
      segment(xx,mask[1]-11,xx+(n-1)*3*k,mask[1]-11-6*k,"#eea631",1.55*k+.01);
    }
  }
}
function combatEffects(pair){
  const lead=pair.find(v=>v.attack);
  if(!lead)return;
  const other=pair[1-lead.i],u=lead.u,z=lead.z;
  const move=lead.beat.move,kick=move==="kick"||move==="sweep";
  const contact=v=>v.world(v.hands[v.dir>0?1:0]);
  const tip=kick?lead.world(lead.feet[lead.dir>0?1:0]):contact(lead);
  const target=contact(other),side=lead.dir*lead.f;
  if(move==="web"){
    strand(tip,target,hold(u,.205,.45,.695,.84),lead.f*6*sin(PI*u*3));
    burst(...target,phase(u,.448,.72),13*z,"#50cee7");
    return;
  }
  const intensity=bump(u,.19,.64);
  if(intensity>.001){
    g.save();g.globalAlpha=.65*intensity;
    g.translate(...tip);g.scale(side*z,lead.f*z);
    for(let n=0;n<3;n++){
      const y=(n-1)*4;
      const trail=new Path2D();trail.moveTo(-4,y);
      trail.quadraticCurveTo(-10,y+(kick?-5:0),-16+abs(n-1)*4,y+(kick?-9:1));
      line(trail,kick?"#50c3e5":"#ffac45",1.9-.32*abs(n-1));
    }
    g.restore();
  }
  if(move==="sweep"||move==="evade")return;
  const spot=blend(tip,target,.5);
  burst(...spot,phase(u,.42,.758),21*z,"#f69b29");
  const flash=bump(u,.39,.61);
  if(flash>.001)spark(...spot,z*flash*12);
}
function duet(pair){
  if(pair[0].kind!==pair[1].kind)return;
  if(pair[0].kind==="duel"){combatEffects(pair);return}
  if(pair[0].kind==="selfie"){
    const v=pair[0],p=v.p,w=hold(p,.266,.394,.68,.756);
    if(w>.002){
      const y=v.y-v.f*(52+22*w),x=v.m.mid+50;
      const wrist=v.world(v.hands[v.dir===1?1:0]);
      strand(wrist,[x,y],w,-v.f*6);
      g.save();g.translate(x,y);g.scale(w,w);g.rotate(-.12*v.f);
      const phone=new Path2D();phone.roundRect(-8,-11,16,22,3);
      shape(phone,"#232b46","#b5ccdc",1);
      oval(0,-2,4.4,4.4,"#e6fafa","#0a1026",1);
      oval(0,-2,3.1,3.1,linear(-3,-4,3,2,"#41e2fb","#254786","#010927"));
      oval(0,7,1.1,1.1,"#d8e6ef");
      const flash=bump(p,.45,.526)+.8*bump(p,.56,.628);
      if(flash>.01)spark(5,-6,14*flash);
      g.restore();
    }
    return;
  }
  if(pair[0].kind==="pull"){
    const arms=pair.map(v=>v.world(v.hands[v.dir===1?1:0]));
    const p=pair[0].p;
    const tension=hold(p,.044,.22,.69,.8);
    const midpoint=blend(...arms,.5+.115*sin(TAU*p*2.6));
    midpoint[1]-=pair[0].f*9*(1-tension);
    if(tension>.01){
      for(const arm of arms)strand(arm,midpoint,tension,4*(1-tension));
      spark(...midpoint,tension*(4+1.4*cos(p*24)));
    }
    burst(...midpoint,phase(p,.69,.857),14,"#5fcde1");
    return;
  }
  if(pair[0].kind!=="pass")return;
  const leader=pair[0].m.lead?pair[0]:pair[1];
  const friend=leader===pair[0]?pair[1]:pair[0],p=leader.p;
  const grip=v=>v.world(v.hands[v.dir===1?1:0]);
  const a=grip(leader),b=grip(friend);
  const ball=hold(p,.145,.479,.523,.852);
  const f=phase(p,.145,.479),r=phase(p,.523,.852);
  const u=blend(a,b,ball);
  u[1]-=leader.f*(flight(f)*64+flight(r)*58);
  const progress=hold(p,.045,.137,.855,.958);
  if(progress>.01){
    strand(p<.5?a:b,u,progress*.84,-leader.f*8);
    orb(...u,4.6*progress,true);
  }
  burst(...b,phase(p,.475,.609),13,"#f8bb50");
  burst(...a,phase(p,.853,.979),12,"#49d5da");
}
function figure(v){
  g.save();
  if(v.hide>0){
    g.beginPath();g.rect(-60,v.f>0?-100:159.5,730,v.f>0?212.5:230);g.clip();
  }
  g.translate(v.X,v.Y);g.rotate(v.a);g.scale(v.z,v.z);
  for(const j of [0,1])leg(j?1:-1,v.feet[j],v.knees[j]);
  if(v.drop>0){
    g.save();g.globalAlpha=v.drop*(1-.8*v.greet);
    for(let k=0;k<3;k++)silk(-5.1,7+k*1.35,5.1,7.4+k*1.35,0,.76);
    g.restore();
  }
  body();
  const front=v.kind==="duel"&&v.guard>.5?(v.dir>0?1:0):-1;
  for(const j of [0,1])if(j!==front)arm(j?1:-1,v.hands[j],v.grips[j],v.twist[j]);
  head(v.hx,v.hy,v.tilt,v.gaze,v.clock,v.rest);
  if(front>=0)arm(v.dir,v.hands[front],v.grips[front],v.twist[front]);
  if(v.hide>0){
    g.save();g.globalAlpha=v.hide;
    for(const s of [-1,1])hand(s*16,7.2-26*v.hide,s,1);
    g.restore();
  }
  if(v.kind==="salute")spark(-21,-25,4.7*bump(v.p,.15,.88));
  if(v.kind==="look")spark(20,-30,3.1*bump(v.p,.18,.7));
  g.restore();
}

// Rasterize poses at 1.5 pixels per logical unit. Keep horizontal travel and
// web anchor positions separate so the same drawing works on any island width.
const density=1.5, scale=.84*density, center=302, half=27/.84;
const clips=[], frames=[];
function capture(name,duration,render){
  const count=Math.round(duration*25)+1;
  const clip={name,ms:Math.round(duration*1000),frames:[]};
  for(let i=0;i<count;i++){
    g.resetTransform();g.clearRect(0,0,320,320);
    g.lineCap="round";g.lineJoin="round";
    const [x,p,actors]=render(duration*i/(count-1));
    g.setTransform(scale,0,0,scale,160-x*scale,160-112*scale);
    for(const v of actors)filament(v);
    for(const v of actors){figure(v);accents(v)}
    if(actors.length===2)duet(actors);
    const pixels=g.getImageData(0,0,320,320).data;
    let l=320,r=0,t=320,b=0;
    for(let j=0;j<320;j++)for(let k=0;k<320;k++){
      if(pixels[(j*320+k)*4+3]>0){
        l=min(l,k);r=max(r,k);t=min(t,j);b=max(b,j);
      }
    }
    if(l<2||r>=318||t<2||b>=318||r<l)throw Error(name+" clipped");
    const v=actors[0];
    let ax=0,ay=0,pin=-1,strength=0;
    if(actors.length===1&&(v.drop||v.web)&&v.kind!=="hangwalk"){
      const [u,w]=v.drop?v.world([0,8.6]):v.world(v.hands[1]);
      ax=(u-x)*scale;ay=(w-112)*scale;
      pin=v.drop?4800:10000;
      strength=v.drop?hold(v.p,.015,.162,.776,.957):v.web;
    }
    const frame={w:r-l+3,h:b-t+3,dx:l-161,dy:t-161,
      data:g.getImageData(l-1,t-1,r-l+3,b-t+3),
      motion:[p*10000,ax,ay,pin,strength*1000].map(Math.round)};
    clip.frames.push(frame);frames.push(frame);
  }
  clips.push(clip);
}
function model(kind,duration,start,end){
  return {kind,duration,start:start-50,end:end-50,face:1,mid:center-50,side:1,
    style:.3,offset:.2,power:.91,beats:2};
}
const travel={run:1.04,creep:1.51,skate:1.07,skid:1.05,dash:.94,feint:1.22,roll:1.19,
  tumble:1.19,kick:1.04,spring:.93,leap:1.15,hops:1.61,reel:1.12,swing:1.55,
  glide:1.45,zip:1.06,hangwalk:2.12,dart:1.28};
const rest={wait:1.32,camera:1.86,freeze:2.1,windmill:1.85,juggle:3.05,salute:1.31,
  duck:1.88,orbit:2.24,look:1.08,nap:3.6,bungee:2.42,pendulum:3.1};
for(const [kind,duration] of Object.entries({...travel,...rest})){
  const distance=travel[kind]?105:0;
  const m=model(kind,duration,center,center+distance);
  capture(kind,duration,t=>{
    const v=pose(sample(m,0,t));
    return [distance?v.x:center,distance?(v.x-center)/distance:0,[v]];
  });
}
// Pair clips share the same boundary pose. Each exchange can be mirrored
// independently to change which player attacks and which dodges.
const rounds={guard:.41,jab:.57,"fight-kick":.78,web:.94,sweep:.85,evade:.67,
  riposte:.63,exit:.63,vault:1.7,pass:2.34,selfie:3.15,pull:2.6};
for(const [name,duration] of Object.entries(rounds)){
  const fight=!["pass","pull","selfie","vault"].includes(name);
  const moves=[0,1].map(i=>{
    const dir=i?-1:1,x=center-dir*half;
    const kind=fight?"duel":name==="vault"&&i?"low":name;
    const m=model(kind,duration,x,name==="vault"?center+dir*half:x);
    m.side=dir;m.lead=!i;m.flip=0;
    if(fight){
      m.approach=.41;
      m.duration=name==="guard"?1.04:duration+1.04;
      m.beats=[{start:.41,sec:duration,move:name==="fight-kick"?"kick":name,attacker:0}];
      if(name==="exit"){m.beats=[];m.duration=1.04}
    }
    return m;
  });
  capture(name,duration,t=>{
    const time=fight&&name!=="guard"?t+.41:t;
    const pair=moves.map((m,i)=>pose(sample(m,i,time)));
    return [center,0,pair];
  });
}
// Rows sorted by height, with one transparent pixel on each side for bilinear sampling.
const width=2048;
let x=0,y=0,row=0;
for(const frame of frames.sort((a,b)=>b.h-a.h)){
  if(x+frame.w>width){x=0;y+=row;row=0}
  frame.x=x;frame.y=y;row=max(row,frame.h);x+=frame.w;
}
const atlas=createCanvas(width,y+row),context=atlas.getContext("2d");
const lines=[];
for(const clip of clips){
  lines.push([clip.name,clip.ms,clip.frames.length].join(" "));
  for(const f of clip.frames){
    context.putImageData(f.data,f.x,f.y);
    lines.push([f.x,f.y,f.w,f.h,f.dx,f.dy,...f.motion].join(" "));
  }
}
const folder="ubuntu/flowisland/pets";
fs.mkdirSync(folder,{recursive:true});
// A shared palette keeps both the single-file EXE and Ubuntu packages small.
require("sharp")(atlas.toBuffer("image/png"))
  .png({palette:true,colours:256,dither:0,effort:7,compressionLevel:9})
  .toFile(folder+"/spider-duo.png").catch(error=>{console.error(error);process.exitCode=1});
fs.writeFileSync(folder+"/spider-duo.txt",lines.join("\n")+"\n");
console.log(clips.length,frames.length,atlas.width,atlas.height);
