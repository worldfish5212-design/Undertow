'use strict';

// Generation space in metres. The shell and all relief share the same station data.
const sides = [-1, 1], rad = Math.PI / 180;
const mix = (a,b,u) => a+(b-a)*u;
const along = (a,b,u) => a.map((v,i) => mix(v,b[i],u));
const ring8 = (xa,xb,w,cf,cr,y) => [
  [xa,y,-w+cf[1]], [xa,y,w-cf[1]], [xa+cf[0],y,w], [xb-cr[0],y,w],
  [xb,y,w-cr[1]], [xb,y,-w+cr[1]], [xb-cr[0],y,-w], [xa+cf[0],y,-w]
];

// Interpolate on the actual strake triangles, including the offset stem and transom.
function hullPt(R,x,y) {
  for (let i=1;i<R.length;i++) for(let k=0;k<5;k++) {
    const l=R[i-1], r=R[i];
    for (const [a,b,c] of [[l[k+1],r[k+1],r[k]],[l[k+1],r[k],l[k]]]) {
      const dx=b[0]-a[0], dy=b[1]-a[1], ex=c[0]-a[0], ey=c[1]-a[1], det=dx*ey-ex*dy;
      if (Math.abs(det)<1e-9) continue;
      const u=((x-a[0])*ey-(y-a[1])*ex)/det, v=((y-a[1])*dx-(x-a[0])*dy)/det;
      if (u>=-1e-7 && v>=-1e-7 && u+v<=1.0000001) return a[2]+u*(b[2]-a[2])+v*(c[2]-a[2]);
    }
  }
  return 0;
}

function foil8(x,c,t,y,z) {
  return [[0,-.35*t],[0,.35*t],[.15,t],[.45,t],[1,.02],[1,-.02],[.45,-t],[.15,-t]]
    .map(([u,d])=>[x+c*u,y,z+d]);
}

// Cut the textured plating in XY. Carry UVs through the clip and return the
// edge of each removed fragment into the recess, even across a panel diagonal.
function pocket(G,P,x,y,w,h,depth) {
  const planes=[[0,x-w/2,1],[0,x+w/2,-1],[1,y-h/2,1],[1,y+h/2,-1]];
  const cut=(poly,k,b,s)=>{
    const out=[];
    poly.forEach((a,i)=>{
      const c=poly[(i+1)%poly.length], d=(a[k]-b)*s, e=(c[k]-b)*s;
      if(d>=0) out.push(a);
      if(d*e<0) out.push(along(a,c,d/(d-e)));
    });
    return out;
  };
  for(let i=G.t.length-1;i>=0;i--) {
    const t=G.t[i];
    if(t.part!=='hull'||!t.uv||planes.some(([k,b,s])=>t.p.every(q=>(q[k]-b)*s<=0))) continue;
    let p=t.p.map((q,j)=>q.concat(t.uv[j]));
    const pieces=[];
    for(const [k,b,s] of planes) { pieces.push(cut(p,k,b,-s)); p=cut(p,k,b,s); }
    if(p.length<3) continue;
    G.t.splice(i,1);
    const xyz=q=>q.slice(0,3), inset=q=>[q[0],q[1],q[2]-Math.sign(q[2])*depth];
    G.keep(()=>G.unit(()=>{
      for(const piece of pieces) for(let j=2;j<piece.length;j++) {
        const tri=[piece[0],piece[j-1],piece[j]];
        G.tri(...tri.map(xyz),t.mat,tri.map(q=>q.slice(3)));
      }
      G.fan(p.map(inset),G.m('#14191D','dark_steel'));
      p.forEach((q,j)=>{
        const r=p[(j+1)%p.length];
        if(planes.some(([k,b])=>Math.abs(q[k]-b)+Math.abs(r[k]-b)<1e-6))
          G.quad(xyz(q),xyz(r),inset(r),inset(q),G.m(P.fitDark));
      });
    }));
  }
}

// Paired pressure/suction sheets. Thin beveled leading and trailing edges
// share the tip. Close the perimeter from the directed edges of sheet one.
function blade(G,K,R,sg,k) {
  const m=G.m(K.bronze,'bronze');
  G.rotX(k*72+sg*20,()=>G.unit(()=>{
    const sheet=side=>[.25,.5,.75,.95].map((r,i)=>{
      const phi=Math.atan(1.1/(Math.PI*r)), a=sg*[0,6,16,28][i]*rad;
      return [-1,0,1].map(u=>{
        const chord=u*[.36,.46,.44,.28][i]*.5;
        const thick=(side*(u ? .14 : .5)+(!u ? .16 : 0))*[.055,.04,.024,.01][i];
        const z=chord*Math.cos(phi)-sg*thick*Math.sin(phi);
        return [R*(sg*chord*Math.sin(phi)+thick*Math.cos(phi)),R*(r*Math.cos(a)-z*Math.sin(a)),R*(r*Math.sin(a)+z*Math.cos(a))];
      });
    });
    const tip=[0,R*Math.cos(32*rad),sg*R*Math.sin(32*rad)];
    const A=sheet(1), B=sheet(-1);
    // Build the two surfaces with opposite, continuous winding through the twist.
    function skin(S,side) {
      const face=(a,b,c)=>side>0?G.tri(a,b,c,m):G.tri(a,c,b,m);
      for(let i=0;i<4;i++) for(let j=0;j<2;j++){
        const a=S[i][j], b=S[i][j+1];
        if(i===3) face(a,tip,b);
        else { face(a,S[i+1][j],b); face(b,S[i+1][j],S[i+1][j+1]); }
      }
    }
    skin(A,1); skin(B,-1);
    for(let i=0;i<3;i++){
      G.quad(A[i][0],B[i][0],B[i+1][0],A[i+1][0],m);
      G.quad(A[i][2],A[i+1][2],B[i+1][2],B[i][2],m);
    }
    G.tri(A[3][0],B[3][0],tip,m); G.tri(A[3][2],tip,B[3][2],m);
    for(let i=0;i<2;i++) G.quad(A[0][i],A[0][i+1],B[0][i+1],B[0][i],m);
  }));
}

function underwater({G,P,H,K,D}) {
  const R=H.rings, shell=(x,y)=>hullPt(R,x,y);
  const window=['#1B1C1E','#24272A','#1B1C1E','#24272A'].map(c=>[c,'rubber']);
  const stations=D ? [[-5,.3,-4.3],[-3.4,1.8,-4.3],[-1,2.4,-4.3,.94],[1.5,2.6,-4.3,.92],[9,2.3,-4.4,.9],[17,1.2,-5],[23,.4,-5.6]]
    : [[1.6,.3,-3.6],[3.4,1.5,-3.6],[5.7,1.88,-3.6],[8,2,-3.6],[10,1.94,-3.66],[14,1.6,-3.8],[21,.5,-4.3]];
  G.keep(()=>G.spindle(stations,window.concat([[P.anti,'paint'],[P.anti,'paint']]),16));
  G.L('01',()=>G.house({x0:D?-1:6,x1:D?19:18,y0:D?-4.15:-3.3,y1:D?-1.75:-1.52,
    w0:D?1.1:.9,w1:D?1.9:1.5,f:1.2,a:3,ch:[.6,.3],col:P.anti,tex:false,bottom:true}));
  const ax=D?15.9:7.6, ay=D?6.3:6;
  pocket(G,P,ax,ay,D?1.8:1.6,D?1.4:1.2,.25);
  if(!D) for(const x of [22,60,118]) pocket(G,P,x,H.dy(x)-.7,1.1,.6,.2);
  for(const s of sides) {
    // Local +z points out of the plating. Preserve handedness on the starboard shell.
    const flush=(x,y,fn)=>G.xf(fn,([u,v,d])=>[x+s*u,y+v,s*(shell(x+s*u,y+v)+d)]);
    G.L('01',()=>flush(ax,ay,()=>G.unit(()=>{
      G.cyl([0,.1,-.26],[0,.1,.035],.42,12,K.dsteel,'dark_steel',.36,'#0E1011');
      G.L('0',()=>{
        const f=D?1.15:1;
        G.box(-.125,.125,-.85*f,.75*f,-.19,.11,K.dsteel,'dark_steel');
        G.box(-.44,.44,-.83*f,-.57*f,-.085,.12,K.steel,'steel');
        for(const side of sides) G.pitch([side*.4,-.53*f,0],-side*35,()=>{
          G.box(side*.4-.45*f,side*.4+.45*f,-.78*f,-.23*f,-.042+side*.009,.075+side*.009,K.dsteel,'dark_steel');
        });
      });
    })));
    if(!D) for(const x of [22,60,118]) G.L('01',()=>flush(x,H.dy(x)-.7,()=>G.keep(()=>{
      G.cyl([0,-.33,-.1],[0,.33,-.1],.09,8,K.steel,'steel',.09,null,'none');
    })));
    G.L('01',()=>{
      const a=D?48:44, b=D?112:96, y=D?-4.4:-3.6;
      const sections=[a,a+3,...R.map(r=>r[1][0]).filter(x=>a+3<x&&x<b-3),b-3,b].map(x=>{
        const z=shell(x,y), d=x===a||x===b?.06:.55;
        return [[x,y+.03,s*(z-.08)],[x,y-.03,s*(z-.08)],[x,y-.03-d*.47,s*(z+d*.88)],[x,y+.03-d*.47,s*(z+d*.88)]];
      });
      G.unit(()=>{
        for(let i=1;i<sections.length;i++) G.orient(null,()=>{
          const a=sections[i-1], b=sections[i], m=G.m(P.anti);
          for(let j=0;j<4;j++) G.quad(a[j],b[j],b[(j+1)%4],a[(j+1)%4],m);
          if(i===1) G.fan(a,m);
          if(i===sections.length-1) G.fan(b,m);
        });
      });
      const chine=x=>{
        const i=R.findIndex(r=>r[4][0]>=x), a=R[i-1][4], b=R[i][4];
        const y=mix(a[1],b[1],(x-a[0])/(b[0]-a[0]));
        return [x,y,s*shell(x,y)];
      };
      const xs=D?[20,36,57,92,126,142]:[4,15,30];
      for(let i=1;i<xs.length;i++) G.cyl(chine(xs[i-1]),chine(xs[i]),D?.14:.1,4,D?P.fitDark:P.fit,'paint',D?.14:.1,null,i===xs.length-1?'end':'none');
    });
    G.L('0',()=>{
      if(D) for(let i=0;i<14;i++){
        const x=24+8.5*i;
        flush(x,H.dy(x)-.45,()=>G.box(-.175,.175,-.06,.06,-.02,.08,P.fitDark));
      }
      for(let i=0;i<8;i++){
        const x=D?126+20*i/7:118+18*i/7;
        flush(x,D?-1.6+i*.18:-1.48+i*.14,()=>G.box(-.3,.3,-.11,.11,-.02,.05,'#9AA0A3','steel'));
      }
    });
    const X=D?139:131, Y=D?-4.4:-3.4, Z=D?4.6:3.6, radius=D?2.4:1.9, hub=D?.5:.4;
    const shaft=x=>[x,Y+(X-x)*1.2/9,s*Z*(1-.2*(X-x)/9)];
    G.cyl(shaft(X-9),shaft(X),.22,10,K.dsteel,'dark_steel',.22,null,'none');
    G.L('01',()=>{
      const u=D?136.8:129.4, [,y,z]=shaft(u);
      let exit=X-9;
      while(exit<X && shell(exit,shaft(exit)[1])>Math.abs(shaft(exit)[2])) exit+=.05;
      G.cyl(shaft(exit-.6),shaft(exit+.8),.42,10,K.dsteel,'dark_steel',.23);
      G.cyl(shaft(u-.6),shaft(u+.6),.34,12,K.dsteel,'dark_steel',.34,null,'both');
      for(const w of D?[3,5.6]:[2.4,4.3]){
        let top=y+.2;
        while(top<0 && shell(u,top)<w) top+=.04;
        top=Math.max(y+.65,top+.16);
        G.house({x0:u-.27,x1:u+.28,y0:y,y1:top,z:(z+s*w)/2,w0:.09,
          B:foil8(u-.27,.55,.09,y,z),T:foil8(u-.27,.55,.09,top,s*w),col:K.dsteel,fin:'dark_steel',tex:false,bottom:false});
      }
    });
    G.at([X,Y,s*Z],0,()=>G.keep(()=>{
      G.cyl([-.6,0,0],[.8,0,0],hub,16,K.bronze,'bronze',hub,null,'both');
      G.cyl([.8,0,0],[1.3,0,0],hub,16,K.bronze,'bronze',.08);
      // Flared blade roots bridge the gap from the shaft boss to r/R=.25.
      for(let k=0;k<5;k++){
        G.L('0',()=>{
          G.rotX(k*72+s*20,()=>G.cyl([0,.28,0],[0,radius*.285,0],.21,6,K.bronze,'bronze',.135));
          blade(G,K,radius,s,k);
        });
        G.L('1',()=>G.rotX(k*72+s*20,()=>G.at([.1,0,0],s*28,()=>G.box(-.07,.07,.04,.93*radius,-.23*radius,.23*radius,K.bronze,'bronze'))));
      }
    }));
    const x=X+2.2, c=D?3.2:2.6, lo=Y-radius*.9, hi=Y+radius*1.15, z=s*Z;
    G.keep(()=>{
      G.house({x0:x,x1:x+c,y0:lo,y1:hi,w0:.24,z,B:foil8(x,c,.16,lo,z),T:foil8(x,c,.24,hi,z),bottom:true,tex:false,col:'#2A2E33'});
      G.box(x+.2,x+c*.65,hi-.012,hi+.028,z-.26,z+.26,K.dsteel,'dark_steel');
      G.cyl([x+.86,hi+.02,z],[x+.86,hi+.62,z],.18,8,K.steel,'steel');
      G.L('0',()=>{for(const f of sides) for(const u of [.23,.5]){
        const y=mix(lo,hi,u), zz=z+f*mix(.16,.24,u);
        G.box(x+.45,x+1.05,y-.11,y+.11,zz-.035,zz+.035,'#9AA0A3','steel');
      }});
    });
  }
}

// Keep new detail vertices off half-millimetre ties when converted to FBX float32.
// The source anchors, signed shell, seat planes and kit meshes stay on their original grid.
function detail(fn) {
  return (ctx,...args)=>{
    const {G,D}=ctx, start=G._uid;
    fn(ctx,...args);
    for(const t of G.t) if(t.u>start) {
      t.p=t.p.map(p=>p.map(v=>Math.round(v*5000)/5000));
      t.detail=fn.name;
      if(t.p.some(p=>Math.abs(p[2])>(D?10.25:8.95))) throw Error('Detail exceeds beam: '+fn.name);
    }
  };
}


// Local x runs along a wall, y runs up it, +z is the exterior.
function onWall(G,h,i,y,u,fn) {
  const j=(i+1)%8, t=(y-h.o.y0)/(h.o.y1-h.o.y0);
  const a=along(h.B[i],h.T[i],t), b=along(h.B[j],h.T[j],t);
  const yaw=Math.atan2(a[2]-b[2],b[0]-a[0]);
  const foot=along(h.B[i],h.B[j],u), head=along(h.T[i],h.T[j],u);
  const rake=(foot[0]-head[0])*Math.sin(yaw)+(foot[2]-head[2])*Math.cos(yaw);
  G.at(along(a,b,u),yaw/rad,()=>fn(Math.hypot(a[0]-b[0],a[2]-b[2])),Math.atan2(rake,head[1]-foot[1])/rad);
}

function rail(G,K,pts,h,step,courses=2) {
  for(let i=1;i<pts.length;i++){
    const a=pts[i-1], b=pts[i], length=Math.hypot(...b.map((v,k)=>v-a[k]));
    const n=Math.ceil(length/step), up=(q,d)=>[q[0],q[1]+d,q[2]];
    G.unit(()=>{
      G.L('0',()=>{
        for(let j=i===1?0:1;j<=n;j++){
          const p=along(a,b,j/n);
          G.cyl(up(p,-.05),up(p,h+.008),.025,4,K.steel,'steel');
        }
        for(let j=1;j<=courses;j++){
          const y=h*j/courses;
          G.cyl(up(a,y),up(b,y),j===courses?.03:.02,4,K.steel,'steel',j===courses?.03:.02,null,i===pts.length-1?'end':'none');
        }
      });
      // A thin two-sided top ribbon avoids a solid wall at medium distance.
      G.L('1',()=>{
        const m=G.m(K.steel,'steel');
        for(const s of sides) {
          const offset=p=>[p[0],p[1],p[2]+s*.014];
          const q=[up(a,h),up(b,h),up(b,h-.075),up(a,h-.075)].map(offset);
          G.quad(...(s===1?q.reverse():q),m);
        }
        if(i===pts.length-1) G.cyl(up(b,-.03),up(b,h+.005),.024,4,K.steel,'steel');
        G.cyl(up(a,-.03),up(a,h+.005),.024,4,K.steel,'steel');
      });
    });
  }
}

// Open chamfered ring with a sloped outer lip. No cap across the opening.
function surround(G,x0,x1,y0,y1,w,t,c,col,fin='paint',bevel=.035) {
  const loop=(d,y)=>{
    const cut=[c-d*.5,c-d*.5];
    return ring8(x0+d,x1-d,w-d,cut,cut,y);
  };
  const a=loop(0,y0), b=loop(bevel,y1), d=loop(t,y1), e=loop(t,y0), m=G.m(col,fin);
  G.unit(()=>{
    for(let i=0;i<8;i++){
      const j=(i+1)%8;
      G.quad(a[i],a[j],b[j],b[i],m);
      G.quad(b[i],b[j],d[j],d[i],m);
      G.quad(d[i],d[j],e[j],e[i],m);
    }
  });
}

// Flush oblong access scuttle in the existing deck UVs, with two hinge
// straps, recessed pull and four small lashing sockets. No overlay mesh.
function accessHatch(p,P,x,z) {
  const outline=(r,col,alpha)=>p.poly([
    [-.78+r,-.32],[-.58,-.52+r],[.58,-.52+r],[.78-r,-.32],
    [.78-r,.32],[.58,.52-r],[-.58,.52-r],[-.78+r,.32]
  ].map(([u,v])=>[x+u,z+v]),col,alpha);
  outline(0,P.edge,.55);
  outline(.044,'#181C20',1);
  outline(.094,P.fitTop,1);
  for(const s of sides) {
    p.rect(x-.83,z+s*.22-.06,.32,.12,P.fit);
    for(const t of sides) {
      p.disc(x+s*1.39,z+t*.87,.11,P.fit);
      p.disc(x+s*1.39,z+t*.87,.071,'#22272D');
    }
  }
  p.rect(x+.29,z-.16,.18,.32,'#25292E');
  p.rect(x+.35,z-.14,.06,.28,P.edge);
}

function foredeck({G,K,H,P,D,HG}) {
  const {dy,dz}=H, x0=D?21:17.5, x1=D?23.8:20.5, w=D?3.3:4.6;
  for(const s of sides) {
    const plate=(u,v,d)=>[mix(x0,x1,u)+d,dy(mix(x0,x1,u))+v,s*w*u];
    const ht=D?.95:1, thick=D?.30:.25;
    G.xf(()=>G.box(0,1,-.22,ht,0,thick,P.upper,'paint',null,'b -x'),q=>plate(...q));
    G.L('01',()=>G.unit(()=>{
      G.xf(()=>G.box(0,1.008,ht-.044,ht+.03,-.038,thick+.04,P.edge,'paint',null,'-x'),q=>plate(...q));
      const n=D?6:5;
      for(let j=0;j<n;j++) G.orient(null,()=>{
        const rib=u=>[plate(u,-.055,thick-.025),plate(u,.88,thick-.025),plate(u,-.055,thick+.6)];
        const u=(j+.5)/n, a=rib(u), b=rib(u+(D?.1:.06)/w), m=G.m(P.fit);
        G.fan(a,m); G.fan(b,m);
        for(let k=0;k<3;k++) G.quad(a[k],b[k],b[(k+1)%3],a[(k+1)%3],m);
      });
    }));
    const cx=D?19.5:11, z=s*(D?1.3:1.5), r=D?1.15:1;
    G.L('01',()=>G.at([cx,dy(cx),z],0,()=>G.unit(()=>{
      G.cyl([0,-.06,0],[0,.25,0],.60*r,16,P.fitDark,'paint',.55*r);
      G.cyl([0,.24,0],[0,.8,0],.38*r,16,K.steel,'steel');
      G.L('0',()=>{
        G.cyl([0,.785,0],[0,.9,0],.44*r,16,P.fitDark,'dark_steel');
        G.cyl([0,.89,0],[0,1.14,0],.25*r,12,K.steel,'steel',.3*r);
      });
    })));
    G.L('0',()=>{
      const a=D?14:6.5,b=D?17.6:9.7, zp=s*(D?.7:1.1), x=D?13.6:6;
      G.xf(()=>{
        G.box(a,b,-.045,.22,zp-.25,zp+.25,K.dsteel,'dark_steel');
        G.box(a+1,a+1.16,.21,.62,zp-.32,zp+.32,P.fit,'paint',K.steel);
        G.cyl([x,-.04,zp],[x,.2,zp],.30,12,K.steel,'steel',.27,'#0E1011');
        for(let i=0;i<10;i++) {
          const u=mix(a+.12,b-.12,i/9);
          if(u>a+.9 && u<a+1.26) continue;
          G.box(u-.08,u+.08,.21,.285,zp-.105,zp+.105,K.steel,'steel');
        }
      },([x,y,z])=>[x,dy(x)+y,z]);
    });
    if(D) for(const x of [23,49]) G.L('01',()=>G.unit(()=>{
      // Stagger the chock and the bitts where the gunwale narrows.
      const z=s*(x===23?2.9:7.45), y=dy(x);
      G.box(x-.7,x+.7,y-.05,y+.1,z-.25,z+.25,P.fitDark);
      for(const dx of [-.39,.39]){
        G.cyl([x+dx,y+.09,z],[x+dx,y+.65,z],.22,10,K.dsteel,'dark_steel',.205,null,'none');
        G.L('1',()=>G.cyl([x+dx,y+.65,z],[x+dx,y+.685,z],.205,10,K.dsteel,'dark_steel',.238));
        G.L('0',()=>G.cyl([x+dx,y+.65,z],[x+dx,y+.73,z],.245,10,K.steel,'steel',.245,null,'both'));
      }
      const xx=x===23?x:x-1.25;
      G.at([xx,dy(xx),s*(dz(xx)-.2)],s>0?0:180,()=>{
        G.box(-.4,.4,-.04,.45,-.125,.125,P.fit,'paint',null,'+z');
        G.tquad([-.4,.45,.125],[.4,.45,.125],[.4,-.04,.125],[-.4,-.04,.125],.8,.49,P.fit,p=>{
          p.rect(.23,.12,.34,.24,K.black);
          for(const x of [.23,.57]) p.disc(x,.24,.12,K.black);
        },{ppm:80,key:'panama'});
      });
    }));
    const pts=(D?[12,19,27,36,44,48]:[9,15,23,31,40]).map(x=>[x,dy(x),s*(dz(x)-.08)]);
    rail(G,K,pts,D?1.05:1,1.5);
    if(D) rail(G,K,[48.17,52].map(x=>[x,dy(x),s*(dz(x)-.08)]),.81,1.5);
  }
  G.L('01',()=>{
    if(D) {
      const roof=HG.roofY;
      // The signed coaming rises only 60 mm above the roof. Keep the apron below it.
      surround(G,84,97.6,roof-.06,roof+.055,4.2,.34,.57,P.fitDark);
      for(const s of sides) G.box(84.61,96.99,roof-.025,roof+.052,s*3.43,s*3.89,P.fitDark);
      for(const s of sides) G.box(87.5,93.5,roof+.043,roof+.06,s*3.85-.25,s*3.85+.25,'#141516','dark_steel');
    } else {
      const y=dy(35.5)+.32;
      surround(G,32.15,38.85,y-.5,y,3.6,.25,.48,P.fit);
      for(const x of [32.45,38.55]) for(const s of sides) G.at([x,y,s*3.27],45,()=>G.box(-.21,.21,-.47,-.018,-.18,.18,P.fitTop));
      G.at([39,y-.37,0],0,()=>G.pitch([0,0,0],30,()=>G.box(-.055,.055,-.12,.32,-1.2,1.2,P.fit)));
    }
  });
}


function door3d({G,K,P},h,slots) {
  for(const i of [2,6]) for(const u of slots) {
    const y=h.o.y0+.2;
    onWall(G,h,i,y,i===2?u:1-u,()=>G.L('01',()=>G.unit(()=>{
      G.box(-.55,.55,0,2.15,-.022,.06,P.fitDark);
      G.box(-.46,.46,.08,2.065,.05,.084,P.upper);
      G.box(-.57,.57,-.055,.134,-.03,.145,P.fit);
      for(const v of [.32,1.02,1.72]) {
        G.cyl([-.47,v,.082],[-.47,v+.17,.082],.04,6,K.steel,'steel',.04,null,'both');
        G.L('0',()=>{
          for(const s of sides) G.box(s*.32-.06,s*.32+.06,v+.15,v+.18,.077,.107,K.dsteel,'dark_steel');
        });
      }
    })));
  }
}

function waist(ctx,doorsDraw) {
  const {G,P,K}=ctx;
  function block(x0,x1,w0,w1,f,cf,cr,n){
    const col=n?P.upper:'#2B3136';
    const h=G.house({x0,x1,y0:7.5,y1:10.9,w0,w1,f,col,top:P.roof,
      B:ring8(x0,x1,w0,cf,cr,7.5),T:ring8(x0+f,x1,w1,cf.map(v=>v*.9),cr.map(v=>v*.9),10.9),
      draw:n?{2:doorsDraw(n),6:doorsDraw(n)}:null,omit:n?[]:[0,4]});
    if(n) door3d(ctx,h,Array.from({length:n},(_,k)=>(k+.5)/n));
  }
  block(41,63.2,7,6.3,2,[1.6,1.2],[.3,.3],2);
  block(63.2,72.8,5.3,5.1,0,[0,0],[0,0],0);
  block(72.8,81.5,7,6.3,0,[.3,.3],[1.6,1.2],1);
  for(const s of sides) {
    G.box(63.19,72.81,10.78,10.895,s*5.08,s*5.65,P.fitDark);
    G.at([0,0,s*6.4],0,()=>G.unit(()=>{
      G.box(64.2,71.2,7.78,8.33,-.48,.48,P.fitDark);
      G.spindle([[64.2,.19,9.07,.45],[65,.88,8.9,.45],[66.1,1.13,8.76,.45],[70.75,1.09,8.74,.45],[71.2,.86,8.73,.45]],
        [P.fit,P.upper,P.fit,P.fitDark].map(c=>[c,'paint']),10);
      for(const f of sides){
        const pts=[[64.23,9.1,f*.07],[65.22,9.02,f*.86],[66.1,8.97,f*1.06],[71.08,8.94,f*1.04]];
        for(let i=1;i<pts.length;i++) G.cyl(pts[i-1],pts[i],.19,8,'#2B2D2F','rubber',.19,null,'both');
      }
      G.box(67.45,68.35,9.04,9.65,-.35,.35,P.fitDark);
      G.L('01',()=>{
        G.box(67.48,67.63,9.64,9.93,-.33,.33,P.glass,'steel');
        for(const x of [64.6,70.8]) {
          G.box(x-.125,x+.125,10.43,10.82,-1.04,.64,P.upper);
          G.box(x-.105,x+.105,9.04,10.45,.39,.61,P.fit);
          G.cyl([x-.19,10.55,-.86],[x+.19,10.55,-.86],.16,8,K.steel,'steel',.16,null,'both');
        }
      });
    }));
  }
}

function bridge(ctx,h) {
  const {G,P,D,K,HG}=ctx;
  const lo=mix(h.o.y0,h.o.y1,D?.26:.72), hi=mix(h.o.y0,h.o.y1,D?.56:.87);
  const t=D?.12:.06, reach=D?.75:.55, brow=D?21.56:16.70;
  for(const i of [7,0,1]) {
    onWall(G,h,i,brow,.5,w=>G.L('01',()=>G.unit(()=>{
      G.box(-w/2-.05,w/2+.05,0,t,-.1,reach,P.upper);
      const n=i===0?(D?4:2):2;
      for(let j=0;j<n;j++){
        const u=w*((j+.5)/n-.5);
        G.at([u,0,0],0,()=>{
          G.orient(null,()=>{
            const rib=x=>[[x,.012,-.04],[x,.012,reach*.85],[x,-.255,-.04]];
            const a=rib(-.05), b=rib(.05), m=G.m(P.fit);
            G.fan(a,m); G.fan(b,m);
            for(let k=0;k<3;k++) G.quad(a[k],a[(k+1)%3],b[(k+1)%3],b[k],m);
          });
        },0);
      }
    })));
    onWall(G,h,i,(hi+lo)/2,.5,w=>G.L('0',()=>{
      const n=Math.max(2,Math.round(w/(D?1.2:1.05))), width=D?.1:.08;
      const half=(hi-lo)*(D?.64:.59);
      for(let k=1;k<n;k++){
        const u=w*(k/n-.5);
        G.box(u-width/2,u+width/2,-half,half,-.035,.143,P.fitDark);
      }
      for(let k=0;k<n;k++){
        const u=w*((k+.5)/n-.5);
        G.box(u-.15,u+.15,half-.115,half-.015,.015,.176,K.dsteel,'dark_steel');
      }
    }));
  }
  for(const s of sides) {
    const x=D?65.1:55, y=D?21.5:16.9, z=D?8.3:7.4, w=D?1.7:1.4;
    const inner=D?6.3:4.8, low=D?HG.roofY+.06:14.9;
    G.unit(()=>{
      G.box(x-w,x+w,low,y,s*inner,s*z,P.upper,'paint',P.roof);
      G.box(x-w+.08,x+w-.08,lo,hi,s*(z-.04),s*(z+.045),P.glass,'steel');
      G.box(x-w-.045,x-w+.04,lo,hi,s*(inner+.08),s*(z-.08),P.glass,'steel');
      for(const a of [-.8,.8]) G.at([x+a,low,s*(z-.67)],s>0?0:180,()=>{
        G.orient(null,()=>{
          const section=v=>[[v,.03,.4],[v,.03,-1.76],[v,D?-.32:-.98,-1.76]];
          const a=section(-.09), b=section(.09), m=G.m(P.fit);
          G.fan(a,m); G.fan(b,m);
          for(let i=0;i<3;i++) G.quad(a[i],a[(i+1)%3],b[(i+1)%3],b[i],m);
        });
      },0);
      G.L('01',()=>{
        G.box(x-.25,x+.25,lo-.52,lo-.04,s*(z-.09),s*(z+.18),P.fitDark);
        G.box(x-.125,x+.125,lo-.46,lo-.11,s*(z+.16),s*(z+.29),s>0?'#B3261E':'#2E8B57');
      });
      G.L('0',()=>{
        G.cyl([x,y-.02,s*(z-.54)],[x,y+1.1,s*(z-.54)],.12,8,P.fit);
        G.cyl([x,y+1.08,s*(z-.54)],[x,y+1.28,s*(z-.54)],.22,12,K.steel,'steel',.19,P.glass,'both');
        for(const dx of [-.63,.63]) G.box(x+dx-.04,x+dx+.04,lo-.04,hi+.04,s*(z+.025),s*(z+.082),P.fitDark);
      });
    });
  }
}

function ladder(G,K,a,b) {
  G.L('0',()=>G.unit(()=>{
    for(const s of sides) G.cyl([a[0],a[1],a[2]+s*.29],[b[0],b[1],b[2]+s*.29],.032,4,K.steel,'steel',.032,null,'both');
    for(let d=.15;d<b[1]-a[1];d+=.3) {
      const [x,y,z]=along(a,b,d/(b[1]-a[1]));
      G.cyl([x,y,z-.31],[x,y,z+.31],.024,4,K.steel,'steel',.024,null,'both');
    }
    for(const p of [a,b]) G.box(p[0]-.18,p[0]+.18,p[1]-.05,p[1]+.05,p[2]-.33,p[2]+.33,K.dsteel,'dark_steel');
  }));
}

function flanks(ctx,h) {
  const {G,P,D,HG,K}=ctx;
  const y=HG.roofY;
  for(const s of sides) {
    const yy=D?12.08:12.9, x=D?94.9:73.5, n=D?8:6, w=D?3.1:2.5;
    const {w0,w1,y0,y1}=h.o, slope=(w0-w1)/(y1-y0);
    G.L('01',()=>G.at([x,yy,s*(w0-slope*(yy-y0))],s>0?0:180,()=>G.unit(()=>{
      const d=D?.18:.12;
      G.box(-w,w,-1.3,1.3,-.06,d,P.fitDark);
      G.box(.09-w,w-.09,-1.21,1.21,d-.018,d+.018,'#1B1E21','dark_steel');
      for(const a of sides) G.box(a*(w-.053)-.032,a*(w-.053)+.032,-1.28,1.28,d-.027,d+.174,P.fit);
      G.L('0',()=>{
        for(const u of [-w*.48,0,w*.48]) G.box(u-.032,u+.032,-1.235,1.235,d+.01,d+.18,P.fitDark);
        for(let i=0;i<n;i++) G.at([0,mix(-1.15,1.15,(i+.5)/n),d+.051],0,()=>{
          G.box(.1-w,w-.1,-.035,.035,-.109,.109,P.fit);
        },-35);
      });
    }),Math.atan(slope)/rad));
    for(const x of D?[99.29,100.71,102.13]:[96.4,97.9]) G.L('01',()=>G.unit(()=>{
      const l=D?.68:.725, z=s*6.5;
      G.at([x,y,z],0,()=>{
        G.box(-l+.04,l-.04,-.16,.27,-.39,.39,P.hull);
      },-s*15);
      G.cyl([x-l,y+.5,z],[x+l,y+.5,z],.33,10,'#B4BAC0','paint',.33,null,'both');
      for(const a of [-.44,.44]) G.cyl([x+a-.048,y+.5,z],[x+a+.048,y+.5,z],.348,10,P.fitDark,'paint',.348,null,'both');
    }));
    if(D) {
      // Short shoulder sponson supports the forward whip beyond the chamfer.
      G.keep(()=>G.box(61.28,66.2,y-.24,y+.045,s*4.46,s*7.28,P.fit));
      G.L('0',()=>{
        rail(G,K,[[61.31,y+.04,s*7.17],[63.31,y+.04,s*7.17]],1,1.2,3);
        rail(G,K,[[66.9,y,s*7.18],[72,y,s*7.18]],1,1.2,3);
        rail(G,K,[[84,y,s*7.27],[90,y,s*7.27],[96,y,s*7.27]],1,1.2,3);
        rail(G,K,[[110.85,y,s*2.38],[114.57,y,s*2.38],[114.57,y,s*.025]],.96,1.2,3);
      });
    } else {
      G.L('01',()=>G.box(HG.xb,HG.x1-.81,y-.07,y+.3,s*6.95,s*7.085,P.fit));
    }
  }
  if(!D){
    ladder(G,K,[60.4,17.43,1.17],[59.61,20.17,1.17]);
    const x=HG.x0+HG.house.f*(10.9-HG.house.y0)/(y-HG.house.y0);
    ladder(G,K,[x-.09,10.91,5.96],[HG.x0+HG.house.f-.1,y-.04,5.96]);
  }
}

function exhaust({G,K,P,D},r3) {
  G.L('01',()=>{
    if(D) {
      const angle=Math.atan2(r3.yc-r3.ys,r3.D-r3.C)/rad;
      for(const s of sides) G.at([r3.C,r3.yc,s*1.56],0,()=>G.pitch([0,0,0],angle,()=>{
        G.box(3.4,6.6,-.055,.048,-1,1,'#141516','dark_steel');
        surround(G,3.27,6.73,-.02,.15,1.13,.145,.21,P.fitDark);
        for(let i=0;i<12;i++) G.box(3.54+i*.25,3.61+i*.25,.039,.085,-.97,.97,K.dsteel,'dark_steel');
      }));
    } else {
      for(const x of [74.79,76.61]) {
        surround(G,x-.87,x+.87,16.68,16.94,1.73,.092,.17,P.fitDark);
        surround(G,x-.903,x+.903,16.79,16.83,1.766,.055,.18,K.dsteel,'dark_steel',.01);
      }
    }
  });
}


function satcom({G,P},x,y,z) {
  G.keep(()=>G.unit(()=>{
    G.cyl([x,y-.035,z],[x,y+.45,z],.38,12,P.fit,'paint',.24);
    const rings=[[.41,.215],[.57,.42],[.88,.405],[1.072,.29],[1.16,.105]];
    for(let i=1;i<rings.length;i++) {
      const [a,r]=rings[i-1],[b,t]=rings[i];
      G.cyl([x,y+a,z],[x,y+b,z],r,12,'#A2A8AE','paint',t,null,i===rings.length-1?'end':'none');
    }
  }));
}

function director({G,P,K},x,y,z,aft=false) {
  G.keep(()=>G.unit(()=>{
    G.cyl([x,y-.07,z],[x,y+.27,z],.365,10,P.fit,'paint',.29);
    for(const s of sides) G.box(x-.16,x+.16,y+.2,y+.72,z+s*.38-.055,z+s*.38+.055,P.fitDark);
    const col=P.sensor;
    for(const s of sides) G.cyl([x,y+.66,z],[x,y+.66+s*.34,z],.38,12,col,'paint',.19);
    const d=aft?1:-1;
    G.cyl([x+.25*d,y+.67,z],[x+.405*d,y+.67,z],.185,10,K.dsteel,'dark_steel',.151,P.glass);
    G.L('0',()=>G.cyl([x+.402*d,y+.67,z],[x+.426*d,y+.67,z],.104,10,P.glass,'steel'));
  }));
}

// Close the omitted facets with a continuous wall, bevel, bezel and recessed
// sensor. Measure the signed distance to each edge in the sloping face plane.
function arrays({G,P,K,D,NF},mast) {
  const sub=(a,b)=>a.map((v,k)=>v-b[k]);
  const dot=(a,b)=>a.reduce((v,x,k)=>v+x*b[k],0);
  const unit=a=>a.map(v=>v/Math.hypot(...a));
  const cross=([x,y,z],[u,v,w])=>[y*w-z*v,z*u-x*w,x*v-y*u];
  for(const i of mast.o.omit) {
    const j=(i+1)%8, wall=[mast.B[i],mast.B[j],mast.T[j],mast.T[i]];
    const [a,b,c,d]=wall, u=unit(sub(b,a)), n=unit(cross(u,sub(d,a))), v=cross(n,u);
    if(Math.abs(dot(n,sub(c,a)))>1e-6) throw Error('Nonplanar mast facet '+i);
    const centre=along(along(a,b,.5),along(d,c,.5),D?.40:.52);
    const point=(x,y,z)=>centre.map((p,k)=>p+x*u[k]+y*v[k]+z*n[k]);
    const w=D?.95:i%4?.93:.78, h=D?1.04:.81;
    const ring=(r,z)=>[[-1,-1],[1,-1],[1,1],[-1,1]].map(([x,y])=>point(x*(w-r),y*(h-r),z));
    const loops=[ring(0,0),ring(.033,-.02),ring(.122,-.02),ring(.146,-.049)];
    const margin=map=>{
      const poly=wall.map(map), corners=loops.flat().map(map);
      const normal=unit(cross(sub(poly[1],poly[0]),sub(poly[3],poly[0])));
      return Math.min(...poly.flatMap((p,k)=>{
        const inward=unit(cross(normal,sub(poly[(k+1)%4],p)));
        return corners.map(q=>dot(sub(q,p),inward));
      }));
    };
    const m=margin(p=>p), native=margin(NF.toNative);
    if(Math.min(m,native)<.151) throw Error('Mast clearance '+i+': '+[m,native]);
    console.log(NF.id,'mast face',i,'minimum margin (model/native m)',m.toFixed(4),native.toFixed(4));
    G.keep(()=>G.unit(()=>{
      let outer=wall;
      const mats=[G.m(P.upper),G.m(P.fit),G.m(K.dsteel,'dark_steel'),G.m(K.black)];
      loops.forEach((inner,k)=>{
        for(let l=0;l<4;l++){
          const r=(l+1)%4;
          // A tapered wall may end inboard of a bezel corner. Pick the
          // interior diagonal of that concave strip and reject foldovers.
          const q=[outer[l],outer[r],inner[r],inner[l]];
          const area=(a,b,c)=>dot(n,cross(sub(b,a),sub(c,a)));
          const forward=()=>area(q[0],q[1],q[2])>0 && area(q[0],q[2],q[3])>0;
          if(!forward()) q.push(q.shift());
          if(!forward()) throw Error('Folded mast strip '+i);
          G.quad(...q,mats[k]);
        }
        outer=inner;
      });
      G.quad(...outer,G.m(P.sensor,'dark_steel'));
      G.L('0',()=>{
        const count=D?4:3;
        for(let k=0;k<count;k++) for(const s of sides) {
          const t=1-2*k/count;
          for(const [x,y] of [[s*(w-.077),s*(h-.077)*t],[-s*(w-.077)*t,s*(h-.077)]])
            G.cyl(point(x,y,-.026),point(x,y,-.009),.026,6,K.steel,'steel');
        }
      });
    }));
  }
}

function mastFarm(ctx,mast,r3) {
  const {G,P,D,K,HG}=ctx, white='#A2A8AE';
  if(D) G.keep(()=>{
    mast=G.house({x0:64.9,x1:71.6,y0:r3.yc,y1:27.4,w0:3.6,w1:1.5,f:1.7,a:1.1,
      ch:[2.98,2.98],ch1:[1.27,1.27],omit:[1,3,5,7],col:P.upper,top:false,tex:false});
    // Share the exact upper rim. Contract every vertex towards the pedestal.
    const top=mast.T.map(([x,,z])=>[mix(x,68.55,.23),27.65,z*.77]);
    G.house({B:mast.T,T:top,x0:66.6,x1:70.5,y0:27.4,y1:27.65,w0:1.5,
      col:P.fit,top:P.roof,tex:false});
  });
  arrays(ctx,mast);
  const x=D?64.76:53.9, y=D?r3.yc:20.55, width=D?1.4:1.2;
  G.keep(()=>G.unit(()=>{
    G.cyl([x,y-.03,0],[x,y+.4,0],.19,8,K.steel,'steel',.14);
    G.box(x-.125,x+.125,y+.39,y+.51,-width,width,P.fitDark,'paint',P.edge);
  }));
  if(D) {
    G.keep(()=>{
      const a=68.55;
      G.cyl([a,27.63,0],[a,27.9,0],.9,16,P.fitDark);
      G.cyl([a,27.89,0],[a,28.55,0],.55,12,white,'paint',.53);
      G.cyl([a,28.54,0],[a,29,0],.4,12,white,'paint',.33);
      G.cyl([a,28.98,0],[a,30.2,0],.04,6,K.steel,'steel',.012);
    });
    for(const s of sides) {
      satcom(ctx,71,r3.yc,s*3.6);
      // The fwd roof corners are chamfered. Seat the yokes on small cheek pads.
      G.keep(()=>G.box(64.76,65.52,r3.yc-.16,r3.yc+.034,s*3.24,s*4.39,P.fit));
      director(ctx,65.15,r3.yc+.034,s*3.9);
      G.L('0',()=>{for(const u of [61.5,71.5]) {
        G.cyl([u,r3.ys-.03,s*6.9],[u,r3.ys+.35,s*6.9],.115,8,P.fitDark);
        G.cyl([u,r3.ys+.33,s*6.9],[u,r3.ys+5.5,s*6.9],.035,4,K.steel,'steel',.018);
      }});
    }
  } else {
    director(ctx,52.9,18.3,0);
    for(const s of sides) {
      satcom(ctx,59.6,20.55,s*1.9);
      G.L('0',()=>{
        G.cyl([57.25,22.51,s*3.41],[57.25,23.12,s*3.41],.247,10,white,'paint',.201);
        G.box(57.12,57.38,22.19,22.32,s*3.48,s*3.72,P.fit);
        G.cyl([57.25,23.88,s*3.4],[57.25,24.01,s*3.4],.122,8,K.steel,'steel',.112,white,'both');
        const y=HG.roofY, x=HG.x1-1.31;
        G.box(x-.14,x+.14,y-.04,y+.28,s*6.48,s*6.72,P.fitDark);
        G.cyl([x,y+.22,s*6.6],[x-4.18,y+.29,s*6.6],.042,5,K.steel,'steel',.019);
      });
    }
    G.L('0',()=>{
      G.box(55.84,56.17,22.94,23.04,-.8,.8,K.dsteel,'dark_steel');
      for(let i=0;i<8;i++) {
        const x=57.4+1.6*Math.cos(i*Math.PI/4), z=1.6*Math.sin(i*Math.PI/4);
        G.cyl([x,24.63,z],[x,25.09,z],.024,4,K.steel,'steel');
      }
      G.box(59.56,60.33,17.32,17.47,2.89,3.95,P.fit);
      for(let j=0;j<3;j++) {
        const a=2*Math.PI*j/3, c=Math.cos(a), b=Math.sin(a);
        G.cyl([60+.24*c,17.46,3.6+.24*b],[60+.053*c,19.8,3.6+.053*b],.038,4,K.steel,'steel');
        G.cyl([60,19.74,3.6],[60+.31*c,19.74,3.6+.31*b],.022,4,K.steel,'steel');
        G.cyl([60+.31*c,19.69,3.6+.31*b],[60+.31*c,19.84,3.6+.31*b],.09,6,P.fitDark);
      }
    });
  }
}

function flight(ctx,fc) {
  const {G,P,H,HG,NF,K,D}=ctx;
  const {x1,hw,jw,top,hh,sill,roofY:y}=HG, w=hw+jw, z=fc.o.z||0;
  const x=fc.o.x1, h=fc.o.y1, span=D?1.38:1.14;
  director(ctx,x-1.47,h,z,true);
  G.L('01',()=>G.at([x-.47,h-.83,z],90,()=>G.unit(()=>{
    G.box(-span,span,-.49,.49,-.36,.18,P.fitDark);
    G.box(.06-span,span-.06,-.405,.405,.166,.225,P.glass,'steel');
    G.box(-span-.09,span+.09,.46,.542,-.42,.53,P.upper);
    G.L('0',()=>{
      const n=Math.round(2*span/.6);
      for(let i=1;i<n;i++){
        const u=mix(-span,span,i/n);
        G.box(u-.033,u+.033,-.432,.424,.208,.27,P.fit);
      }
    });
  }),-10));
  const head=top+hh;
  G.keep(()=>{
    G.box(x1-.45,x1-.02,head-.016,head+.45,-w,w,P.fitDark,'paint',null,'+x');
    G.tquad([x1-.02,head+.45,w],[x1-.02,head+.45,-w],[x1-.02,head-.016,-w],[x1-.02,head-.016,w],
      w*2,.466,P.fitDark,(p,width)=>p.hazard(.06,.045,width-.12,.37),{ppm:42});
  });
  for(const s of sides) {
    // Keep the full clear opening, including the additional 200 mm bay margin.
    G.L('01',()=>G.box(x1-.08,x1+.038,sill-.02,top-.015,s*(hw+.008),s*(hw+.078),K.steel,'steel'));
    G.L('0',()=>{
      for(const u of [w+.175,w+.706]){
        G.at([x1-.25,y-.4,s*u],90,()=>{
          G.box(-.164,.164,-.12,.12,-.676,.025,P.fitDark);
          G.at([0,0,0],0,()=>{
            G.box(-.225,.225,-.15,.15,-.06,.24,P.fit);
            G.box(-.18,.18,-.106,.106,.223,.268,'#DDE3E6');
          },-25);
        });
      }
    });
  }
  G.part('deck_gear',()=>{
    const y=H.dy(NF.landX), end=D?147.8:139.7;
    G.L('01',()=>G.unit(()=>{
      G.box(x1+.3,NF.landX-.59,y-.022,y+.007,-.2,.2,K.dsteel,'dark_steel');
      for(const s of sides) G.box(x1+.32,NF.landX-.61,y+.002,y+.018,s*.13,s*.192,K.steel,'steel');
      G.box(NF.landX-.6,NF.landX+.6,y-.01,y+.02,-.6,.6,K.steel,'steel',K.dsteel);
    }));
    G.L('0',()=>{
      const step=D?2.8:2.6;
      for(let x=D?12:4;x<end;x+=step) if(x>x1+.4)
        for(let j=-3;j<=3;j++) {
          const z=j*step;
          if(Math.abs(z)>H.dz(x)-.08 || (j===0 && x<NF.landX+.7)) continue;
          G.cyl([x,y-.009,z],[x,y+.019,z],.06,6,K.steel,'steel',.057,P.fitDark);
        }
      const hinge=(p,yaw)=>G.at(p,yaw,()=>{
        G.box(-.03,.03,-.048,.252,-.05,.024,P.fitDark);
        G.cyl([-.111,.196,0],[.111,.196,0],.062,6,K.steel,'steel',.062,null,'both');
      });
      for(const s of sides) for(let x=NF.netX;x<end-.5;x+=2.7) hinge([x,y,s*H.dz(x)],s>0?0:180);
      for(let z=.3-H.dz(end);z<H.dz(end)-.5;z+=2.7) hinge([D?148:140,y,z],90);
      const x=D?147.4:139.6;
      G.box(x-.093,x+.093,y-.02,y+.16,-3.1,-2.88,P.fitDark);
      G.cyl([x,y+.11,-3],[x,y+.11,.4],.048,6,K.steel,'steel',.025,null,'both');
      const stern=D?150:140, height=D?4.6:6.4;
      G.box(stern-.34,stern+.13,height-.125,height+.125,-.175,.175,P.fitDark);
      G.box(stern+.115,stern+.159,height-.084,height+.084,-.134,.134,'#DDE3E6');
    });
  });
  if(D) G.L('01',()=>{
    G.box(149.94,150.1,1,4,-1.9,1.9,P.fitDark,'paint',null,'+x');
    G.tquad([150.1,4,1.9],[150.1,4,-1.9],[150.1,1,-1.9],[150.1,1,1.9],3.8,3,P.fitDark,p=>{
      p.rect(.105,.1,3.59,2.8,P.upper);
      p.frame(.21,.19,3.38,2.58,.055,P.fit);
      p.hazard(.14,2.51,3.52,.31);
      p.text('RHIB',1.9,1.48,.33,P.mark);
    });
    for(const z of [-1.38,0,1.38]) G.cyl([150.09,1.04,z-.24],[150.09,1.04,z+.24],.103,8,K.steel,'steel',.103,null,'both');
  });
}


// Texture operations in metres. Film and finish are written together.
function draft(p,h,P) {
  const heavy=P.name==='PALA';
  for(const x of heavy?[17,144]:[8,136]) for(let i=0;i<10;i++) {
    const y=h-.085-i*.2, tick=i%5===0?.29:.165;
    p.rect(x-tick/2,y,tick,.039,P.mark);
    p.text(String(8+i*2),x+(p.flip?-.255:.255),y+.06,.105,P.mark);
  }
}

function scuppers(p,P) {
  const heavy=P.name==='PALA';
  function drip(x,y,length) {
    for(let j=0;j<8;j++){
      const w=.21-j*.019;
      p.rect(x-w/2,y+length*j/8,w,length/8+.016,heavy?P.anti:'#242B31',(heavy?.18:.09)*(1-j/9));
    }
  }
  for(let i=0;i<14;i++){
    const x=heavy?24+i*8.5:22+i*8.7;
    drip(x,.47,heavy?1.2:.62);
    if(!heavy) {
      p.rect(x-.09,.38,.18,.12,P.fitDark);
      for(const s of sides) p.disc(x+s*.09,.44,.06,P.fitDark);
    }
  }
  if(heavy) for(const x of [15.27,15.68,16.23,16.58]) drip(x,3.4,1.2);
}

function nonskid(p,P,x0) {
  const {cv,ppm}=p;
  let seed=21977;
  p.fin(x0,0,cv.w/ppm-x0,cv.h/ppm,'rubber');
  for(let y=0;y<cv.h;y+=1.5) for(let x=x0*ppm;x<cv.w;x+=1.5) {
    seed=(Math.imul(seed,1664525)+1013904223)>>>0;
    const f=seed/4294967296-.5;
    cv.rect(x,y,x+1.5,y+1.5,f<0?[0,0,0]:[255,255,255],Math.abs(f)*.08);
  }
  const step=P.name==='PALA'?2.8:2.6;
  for(let x=P.name==='PALA'?12:4;x<cv.w/ppm;x+=step) if(x>x0)
    for(let j=-3;j<=3;j++) p.ring(x,cv.h/(2*ppm)+j*step,.142,.041,'#101317',.77);
}

function soot(p,x,y,down=false) {
  const {cv,ppm}=p;
  for(let j=0;j<cv.h;j++) for(let i=0;i<cv.w;i++) {
    const u=i/ppm-x, v=j/ppm-y, a=down?v:u, b=down?u:v;
    const d=Math.hypot(a/(a>0?3:1.3),b/1.54);
    if(d>=1) continue;
    const alpha=.35*(1-d)+.11*Math.exp(-Math.pow((d-.45)*12,2));
    const o=4*(j*cv.w+i);
    for(let k=0;k<3;k++) cv.d[o+k]=mix(cv.d[o+k],26+2*k,alpha);
    if(d<.74) p.fin(i/ppm,j/ppm,1/ppm,1/ppm,'dark_steel');
  }
}

function upperDetails(ctx) {
  const {G,K,P,D,HG}=ctx;
  G.L('0',()=>{
    // Folded davit sheaves, raft cradle shoulders and retaining bands.
    for(const s of sides) {
      for(const x of D?[99.29,100.71,102.13]:[96.4,97.9]){
        for(const dx of [-.44,.44]) G.at([x+dx,HG.roofY,s*6.5],0,()=>{
          for(const a of sides) G.at([0,.16,a*.295],0,()=>{
            G.box(-.072,.072,-.17,.29,-.04,.04,P.hull);
          },-a*19);
        });
      }
      if(!D) {
        for(const x of [64.6,70.8]){
          const z=s*6.92;
          G.cyl([x-.17,9.35,z],[x+.17,9.35,z],.157,10,K.steel,'steel',.157,null,'both');
          G.cyl([x+.153,9.35,z],[x+.20,9.35,z],.078,8,K.dsteel,'dark_steel');
        }
        for(const x of [66.36,67.2,68.64,69.48,70.32]){
          const collar=u=>along([66.1,8.97,s*7.46],[71.08,8.94,s*7.44],(u-66.1)/4.98);
          G.cyl(collar(x-.042),collar(x+.042),.204,8,P.fitDark,'rubber',.204,null,'both');
        }
      }
    }
  });
}


// Squared distance to a projected triangle, including the interior and edge
// minima. Checking vertices alone misses a long rail cutting through a disc.
function planDistance2(tri,x,z) {
  let d=Infinity, left=true, right=true;
  for(let i=0;i<3;i++) {
    const a=tri[i], b=tri[(i+1)%3], dx=b[0]-a[0], dz=b[2]-a[2];
    const u=x-a[0], v=z-a[2], cross=dx*v-dz*u;
    left &&= cross>0; right &&= cross<0;
    const t=Math.max(0,Math.min(1,(u*dx+v*dz)/(dx*dx+dz*dz||1)));
    d=Math.min(d,(u-t*dx)**2+(v-t*dz)**2);
  }
  return left||right ? 0 : d;
}

function verifyDetails({G,HG},anchors,roof) {
  const limits=Object.entries(anchors).filter(([k])=>/^Anchor_(MainGun|CIWS)/.test(k))
    .map(([k,[x,y,z]])=>[k,x,y,z,k==='Anchor_MainGun'?3.2:2.4]);
  if(anchors.Anchor_RadarSpin) limits.push(['RadarSpin',57.4,anchors.Anchor_RadarSpin[1]-.28,0,3]);
  if(roof) for(const [name,x,z] of roof.points) limits.push([name,x,HG.roofY-.1,z,.6]);
  const bay=HG.bay;
  for(const {p,detail} of G.t) if(detail){
    const high=Math.max(...p.map(q=>q[1]));
    for(const [name,x,y,z,r] of limits) if(high>y && planDistance2(p,x,z)<r*r)
      throw Error(detail+' crosses '+name+' clearance: '+JSON.stringify(p));
    const intersects=(x0,x1,y0,y1,w)=>![
      [0,x0,1],[0,x1,-1],[1,y0,1],[1,y1,-1],[2,-w,1],[2,w,-1]
    ].some(([k,b,s])=>p.every(q=>(q[k]-b)*s<=0));
    if(intersects(HG.xb,HG.xi,HG.sill,HG.cy,HG.rw) ||
       intersects(bay.x0-.2,bay.x1+.2,bay.y0-.2,bay.y1+.2,bay.hw+.2))
      throw Error(detail+' enters hangar keepout: '+JSON.stringify(p));
  }
}


module.exports = {
  ring8, accessHatch, doorStencil, draft, scuppers, nonskid, soot, verifyDetails,
  underwater: detail(underwater), foredeck: detail(foredeck), waist: detail(waist),
  door3d: detail(door3d), bridge: detail(bridge), flanks: detail(flanks),
  exhaust: detail(exhaust), mastFarm: detail(mastFarm), flight: detail(flight),
  upperDetails: detail(upperDetails)
};

// Project the fallback door stencil through the same two UV triangles used
// by each wall strip. Straight texture rectangles lean away from the leaves
// on a wall with different fore and aft rakes.
function doorStencil(p,w,h,{B,T,i,strips},slot) {
  const j=(i+1)%8, dx=Math.sign(B[j][0]-B[i][0]);
  const y=T[i][1]-B[i][1], rise=Math.hypot(y,T[i][2]-B[i][2]);
  const anchor=mix(mix(B[i][0],B[j][0],slot),mix(T[i][0],T[j][0],slot),.2/y);
  const uv=(a,b)=>{
    const t=.2/y+b/rise, d=(anchor-mix(B[i][0],T[i][0],t))*dx+a;
    const foot=w/strips, head=Math.abs(T[j][0]-T[i][0])/strips;
    const width=mix(foot,head,t), index=Math.floor(d/width), r=d-index*width;
    const u=(index+Math.min(1-t,r/foot)+Math.max(0,(r-foot*(1-t))/head))/strips;
    return [w*(.002+.996*u),h*(.998-.996*t)];
  };
  const patch=(x,y,dx,dy)=>p.poly([uv(x,y),uv(x+dx,y),uv(x+dx,y+dy),uv(x,y+dy)],'#000000',.48);
  for(const a of [-.44,.39]) patch(a,.045,.05,1.94);
  for(const b of [.045,1.935]) patch(-.39,b,.78,.05);
  patch(.22,.91,.1,.22);
}

