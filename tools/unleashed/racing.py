"""Convert authored TDF section graphs to a continuous Reflex lap, a start chute and the lap's forks (race.rxrace, RXRA v3).

A point carries its two authored edge points (x y z, left x z, right x z, speed) and the line runs midway between them: the source's
own centre line sits up to 40 ft off that midpoint and zig-zags in places (SM03). The edge points are written as they are, not as
widths: an edge rebuilt from the line's direction and a half width left the authored edge at every corner (a spike into the track
at a square corner's inside, a bulge past the bales where the cross-sections are skewed).
A section with more than one link forks: the lap follows the lowest link, every other one is written as a branch from the fork
to where it rejoins the lap (SX10, SX16, MC06's second loop)."""
import math,struct
import numpy as np

VERSION=3
MAX_BRANCHES=8
# ft each edge point is moved out, along its cross-section, by kind (1 supercross: its lanes are tight, 0 the rest), at most half the clearance to the nearest part of
# the lap more than SEPARATION ft of lap away (CAPPED), so two parts of the track never grow into each other.
MARGIN={1:0.0,0:8.0};CAPPED=True;SEPARATION=450.0

# MX Unleashed (the PS2 game before this one): its authored edges reach into the neighbouring lane around hairpin islands and where two
# parts of the lap run side by side (up to ~30 ft; the original game did not mind, Reflex's tracker seats the rider on the other lane and
# resets him for riding the wrong way). CLIP: an edge point inside another part of the lap (between CLIP_NEAR and CLIP_FAR ft of lap away:
# what the tracker can reach from there; lanes further apart along the lap keep their authored room) is pulled
# back along its cross-section by half its depth there, so both lanes end on the line midway between them. Not at a crossover (the
# point's own line is inside the other part too: the track really passes over itself), and never by more than CLIP_MOST of the half width.
CLIP_NEAR=40.0;CLIP_FAR=500.0;CLIP_MOST=0.6;CLIP_GAP=0.5

# A course whose start trigger is its finish line gets the whole lap from the line as its start chute. Riders stand behind the start
# gate's bar (the gate kit's slots, ~7 ft back), so where the bar is less than CHUTE_IN ft past the line they stood behind the chute's
# first point, outside every segment of the route: OFF TRACK from the gate on, no race line, the race never under way (MX Unleashed
# Rattlesnake Pass, Manassas Park, Sliderock). There the chute starts CHUTE_BACK ft behind the bar instead and runs to the line.
CHUTE_IN=20.0;CHUTE_BACK=50.0
def clip_lanes(loop,along,total):
    n=len(loop)
    def inside(j,x,z):
        a=loop[j];b=loop[(j+1)%n];quad=((a[3],a[4]),(b[3],b[4]),(b[5],b[6]),(a[5],a[6]));sign=0
        for (px,pz),(qx,qz) in zip(quad,quad[1:]+quad[:1]):
            c=(qx-px)*(z-pz)-(qz-pz)*(x-px)
            if abs(c)<1e-9:continue
            if sign and (c>0)!=(sign>0):return False
            sign=1 if c>0 else -1
        return sign!=0
    def seg(px,pz,qx,qz,x,z):
        dx=qx-px;dz=qz-pz;l=dx*dx+dz*dz;t=0.0 if l<1e-12 else max(0.0,min(1.0,((x-px)*dx+(z-pz)*dz)/l))
        return math.hypot(x-px-dx*t,z-pz-dz*t)
    def far(i,j):
        gap=abs(along[i]-along[j]);gap=min(gap,total-gap);k=(j+1)%n;end=abs(along[i]-along[k]);end=min(end,total-end)   # the nearer end: a straight can be one 700 ft piece (Nat14)
        gap=min(gap,end);return CLIP_FAR>gap>CLIP_NEAR and j!=i and k!=i
    box=[]
    for j in range(n):
        a=loop[j];b=loop[(j+1)%n];xs=(a[3],a[5],b[3],b[5]);zs=(a[4],a[6],b[4],b[6]);box.append((min(xs),max(xs),min(zs),max(zs)))
    def hits(i,x,z):return [j for j in range(n) if box[j][0]<=x<=box[j][1] and box[j][2]<=z<=box[j][3] and far(i,j) and inside(j,x,z)]
    cross=[bool(hits(i,loop[i][0],loop[i][2])) for i in range(n)]
    cross=[cross[i] or cross[i-1] or cross[(i+1)%n] or cross[i-2] or cross[(i+2)%n] for i in range(n)]
    moves=[]
    for i,q in enumerate(loop):
        if cross[i]:continue
        for o in (3,5):
            x,z=q[o],q[o+1];h=math.hypot(x-q[0],z-q[2]);deep=0.0
            if not h>.001:continue
            for j in hits(i,x,z):
                a=loop[j];b=loop[(j+1)%n]
                deep=max(deep,min(seg(a[3],a[4],b[3],b[4],x,z),seg(a[5],a[6],b[5],b[6],x,z)))
            if deep>0:moves.append((i,o,min(deep/2+CLIP_GAP,h*CLIP_MOST)/h))
    for i,o,k in moves:
        q=loop[i];q[o]+=(q[0]-q[o])*k;q[o+1]+=(q[2]-q[o+1])*k

# MX Unleashed, per track (mxu_tracks.json "edge_moves": rows of from x z, to x z in level space): an authored edge point that does not
# sit where the track's tuff blocks do (a hairpin island that ends short of its cap of blocks, an island wider than its row of stakes)
# is put there. Every edge point within MOVE_NEAR ft of a row's first point moves to its second.
MOVE_NEAR=2.0
def move_edges(loop,moves):
    for q in loop:
        for o in (3,5):
            for fx,fz,tx,tz in moves:
                if math.hypot(q[o]-fx,q[o+1]-fz)<=MOVE_NEAR:q[o]=float(tx);q[o+1]=float(tz);break

def payload(course,center,sample,kind=0,clip=False,moves=None,bar=None):
    """bar: where the start gate's bar stands (level x, z: startgate.pose), or None."""
    sections=course['sections'];order=[];seen={};current=0
    while current not in seen:
        if current not in sections:raise ValueError('Broken source section link')
        seen[current]=len(order);order.append(current)
        links=sections[current]['links']
        if not links:raise ValueError('Source route is point-to-point')
        current=links[min(links)]
    split=seen[current]
    def concat(ids):
        points=[]
        for sid in ids:
            part=sections[sid]['points']
            if points and np.linalg.norm(np.array(points[-1]['centre'])-part[0]['centre'])>2:raise ValueError('Disconnected source sections')
            points.extend(part[1:] if points else part)
        return points
    raw=concat(order[split:])
    if len(raw)<4 or np.linalg.norm(np.array(raw[0]['centre'])-raw[-1]['centre'])>2:raise ValueError('Source route has no closed circuit')
    # which authored edge is Reflex's left (-forward.z, forward.x): one answer for the whole course, from the lap
    side=0.0
    for a,b in zip(raw,raw[1:]):
        fx=b['centre'][0]-a['centre'][0];fz=b['centre'][2]-a['centre'][2];dx=a['left'][0]-a['right'][0];dz=a['left'][2]-a['right'][2]
        side+=fx*dz-fz*dx
    flip=side<0
    def half(q):return math.hypot(q[5]-q[3],q[6]-q[4])/2
    def point(p):
        left,right=(p['right'],p['left']) if flip else (p['left'],p['right']);x=(left[0]+right[0])/2;z=(left[2]+right[2])/2
        h=math.hypot(right[0]-left[0],right[2]-left[2])/2;k=(5.0 if h<5 else 150.0 if h>150 else h)/h if h>.001 else 1.0
        return [x-center[0],float(sample(x,z)),z-center[1],x+(left[0]-x)*k-center[0],z+(left[2]-z)*k-center[1],x+(right[0]-x)*k-center[0],z+(right[2]-z)*k-center[1],45.0]
    loop=[point(p) for p in raw[:-1]]
    # the margin: each point's lap distance (of its nearest lap point when it is not on the lap) and the clearance to the lap's far parts
    along=[0.0]
    for a,b in zip(loop,loop[1:]+loop[:1]):along.append(along[-1]+math.hypot(b[0]-a[0],b[2]-a[2]))
    total=along.pop();bare=[(q[0],q[2],half(q)) for q in loop];margin=MARGIN[kind]
    def widen(q,at=None):
        if not margin:return q
        if at is None:at=along[min(range(len(bare)),key=lambda i:math.hypot(bare[i][0]-q[0],bare[i][1]-q[2]))]
        m=margin
        if CAPPED:
            for (x,z,h),d in zip(bare,along):
                gap=abs(d-at);gap=min(gap,total-gap)
                if gap>SEPARATION:m=min(m,max(0.0,(math.hypot(x-q[0],z-q[2])-h-half(q))/2))
        h=half(q)
        if not h>.001:return q
        k=min(h+m,150.0)/h
        q[3:7]=[q[0]+(q[3]-q[0])*k,q[2]+(q[4]-q[2])*k,q[0]+(q[5]-q[0])*k,q[2]+(q[6]-q[2])*k];return q
    for q,d in zip(loop,along):widen(q,d)
    if clip:clip_lanes(loop,along,total)
    if moves:move_edges(loop,moves)
    finish=course['gates']['finish_gate'];target=np.array(finish.pos)[[0,2]]-center
    k=min(range(len(loop)),key=lambda i:np.linalg.norm(np.array(loop[i])[[0,2]]-target))
    lap=loop[k:]+loop[:k]+[loop[k]]
    if split:
        lead=[widen(point(p)) for p in concat(order[:split])]+loop[1:k+1]
    else:
        start=np.array(course['gates']['start_gate'].pos)[[0,2]]-center
        j=min(range(len(loop)),key=lambda i:np.linalg.norm(np.array(loop[i])[[0,2]]-start))
        lead=loop[j:k+1] if j<k else loop[j:]+loop[:k+1]
        if len(lead)<2:lead=[loop[(k-1)%len(loop)],loop[k]]
        if j==k and bar is not None:
            # where the bar stands along the lap, from the line (+ past it, - before it)
            nb=min(range(len(loop)),key=lambda i:math.hypot(loop[i][0]-bar[0],loop[i][2]-bar[1]));p0,p1=loop[nb],loop[(nb+1)%len(loop)]
            sx=p1[0]-p0[0];sz=p1[2]-p0[2];sl=math.hypot(sx,sz)
            s=along[nb]+(((bar[0]-p0[0])*sx+(bar[1]-p0[2])*sz)/sl if sl>0 else 0)-along[k]
            s-=total*math.floor(s/total+0.5)
            if s<CHUTE_IN:
                # from a point CHUTE_BACK ft behind the bar (between two lap points: they stand up to ~120 ft apart, and the scenery
                # trusts a gate model only within 120 ft of the chute's start) on to the line, round the lap again when the bar is past it
                def rel(i):r=along[i]-along[k];return r-total*math.floor(r/total+0.5)
                def step(i):return total-along[i] if i+1==len(loop) else along[i+1]-along[i]
                back=k;n=0
                while n<len(loop) and rel(back)>s-CHUTE_BACK:back=(back-1)%len(loop);n+=1
                at=(back+1)%len(loop);st=step(back);t=(s-CHUTE_BACK-rel(back))/st if st>0 else 0
                head=[a+(b-a)*t for a,b in zip(loop[back],loop[at])];head[1]=float(sample(head[0]+center[0],head[2]+center[1]))
                lead=[head,loop[at]];walked=st*(1-t)
                while not(at==k and walked>=CHUTE_BACK):walked+=step(at);at=(at+1)%len(loop);lead.append(loop[at])
    # The forks: every link of a lap section but the lowest, followed (by lowest links from there) until it reaches a lap section again.
    # A branch leaves the lap where the next lap section begins (the fork section's end) and joins it where that section begins.
    begins={};first=0
    for sid in order[split:]:
        begins[sid]=first%len(loop);first+=len(sections[sid]['points'])-1
    branches=[]
    for n,sid in enumerate(order[split:]):
        after=order[split:][(n+1)%(len(order)-split)]
        for key in sorted(sections[sid]['links'])[1:]:
            path=[];current=sections[sid]['links'][key]
            while current in sections and current not in begins and current not in path and sections[current]['links']:
                path.append(current);links=sections[current]['links'];current=links[min(links)]
            if not path or current not in begins:continue
            try:points=concat(path)
            except ValueError:continue
            ends=raw[begins[after]],raw[begins[current]]
            if np.linalg.norm(np.array(points[0]['centre'])-ends[0]['centre'])>2 or np.linalg.norm(np.array(points[-1]['centre'])-ends[1]['centre'])>2:continue
            leave,join=(begins[after]-k)%len(loop),(begins[current]-k)%len(loop) or len(loop)
            if (leave,join,path) not in branches:branches.append((leave,join,path))
    branches=branches[:MAX_BRANCHES]
    # The track's logical start/finish planes exactly meet its exported sections.
    # where: indices of points whose place in the dense list is wanted (a dropped point's is the next one's: they are within .01).
    def dense(points,where=()):
        out=[];index={}
        for i,(a,b) in enumerate(zip(points,points[1:])):
            index[i]=len(out)
            d=math.hypot(b[0]-a[0],b[2]-a[2])
            if d<.01:continue
            for s in range(max(1,math.ceil(d/10))):
                n=max(1,math.ceil(d/10));out.append([x+(y-x)*s/n for x,y in zip(a,b)])
        index[len(points)-1]=len(out)
        return out+[points[-1]],[index[i] for i in where]
    forks=[(leave,join,[lap[leave]]+[widen(point(p)) for p in concat(path)[1:-1]]+[lap[join]]) for leave,join,path in branches]
    lap,marks=dense(lap,[i for leave,join,_ in forks for i in (leave,join)]);lead,_=dense(lead)
    forks=[(marks[2*i],marks[2*i+1],dense(points)[0]) for i,(_,_,points) in enumerate(forks)]
    forks=[f for f in forks if len(f[2])>=2]
    if max(len(lap),len(lead),*(len(p) for _,_,p in forks))>4096 or 104+32*(len(lap)+len(lead))+sum(12+32*len(p) for _,_,p in forks)>164000:raise ValueError('Race route too long')
    gates=[]
    for points in (lead,lap):
        a,b=points[0],points[1];d=np.array([b[0]-a[0],0,b[2]-a[2]]);d/=np.linalg.norm(d)
        gates.extend([*a[:3],*d,-d[2],0,d[0],2*half(a)])
    out=struct.pack('<4s4I20f',b'RXRA',VERSION,kind,len(lap),len(lead),*gates)+b''.join(struct.pack('<8f',*p) for p in lap+lead)
    if forks:out+=struct.pack('<I',len(forks))
    for leave,join,points in forks:out+=struct.pack('<3I',leave,join,len(points))+b''.join(struct.pack('<8f',*p) for p in points)
    return out

def assets(source,track,center,sample,bar=None):
    import pak,tdf
    p=pak.Pak(source/'Game Files/data'/f'{track}.pak')
    try:
        name=f'Data/Env/{track}/{track}.tdf'
        if not any(e.name.lower().replace('\\','/')==name.lower() for e in p.entries):return None,'No authored race route'
        course=tdf.parse(p.read(name))
        return payload(course,center,sample,1 if track.startswith('SX') else 0,bar=bar),None
    except ValueError as e:return None,str(e)
    finally:p.close()
