#include "fmt_modtrack.h"
#include "fmt_vfs.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <math.h>
#include <zlib.h>
static float* heights;
static uint8_t* surface;
static int imported_surface;
static float pose[6];
static int terrain_spacing=2;
int fmt_modtrack_spacing(void) { return terrain_spacing; }
static struct { uint32_t driver; int lap,sector; } lap_gates[32];
static struct { uint32_t driver,node; float time; int attempts; } recoveries[32];
static uint8_t* race_stream; static uint32_t race_size; static float race_gate[10];
static int build_race(const uint8_t* data,uint32_t size,uint8_t** out,uint32_t* bytes,float gate[10]);
int fmt_modtrack_racing(void) { return race_stream != NULL; }
const float* fmt_modtrack_gate(void) { return race_gate; }
const uint8_t* fmt_modtrack_race_stream(uint32_t* size) { *size=race_size;return race_stream; }
static uint8_t* collision; static uint32_t collision_count, collision_world;
int fmt_modtrack_active(void) { return heights != NULL; }
/* The start gate kit: kit_pose = the drop bar's place and the riding direction in this level; kit_from = the donor frame (the
 * donor gate's axes at the donor drop bar), set when the scene is read. kit_state 0 none, 1 pose known, 2 donor frame known. */
static float kit_pose[6], kit_from[16]; static int kit_state;
int fmt_modtrack_kit(void) { return kit_state==2; }
int fmt_modtrack_kit_entity(const char* type,const char* name) {
    if(!kit_state||!type)return 0;
    if(!strcmp(type,"DropGateRSData")||!strcmp(type,"ThirtySecondBoardRSData"))return 1;
    return !strcmp(type,"CollisionRSData")&&name&&!strcmp(name,"TO_StartingGate");
}
void fmt_modtrack_kit_donor(const float* gate,const float* drop) {
    if(!kit_state)return;
    if(!gate||!drop){kit_state=0;return;}
    memcpy(kit_from,gate,sizeof kit_from);memcpy(kit_from+12,drop+12,3*sizeof(float));kit_state=2;
}
void fmt_modtrack_kit_matrix(float m[16]) {
    if(kit_state!=2)return;
    /* m' = m * inverse(from) * to, row vectors; both frames are rotations about y with a translation */
    const float* f=kit_from; float length=hypotf(kit_pose[3],kit_pose[5]), x=kit_pose[3]/length, z=kit_pose[5]/length;
    const float to[16]={z,0,-x,0, 0,1,0,0, x,0,z,0, kit_pose[0],kit_pose[1],kit_pose[2],1};
    float inv[16]={f[0],f[4],f[8],0, f[1],f[5],f[9],0, f[2],f[6],f[10],0, 0,0,0,1};
    for(int c=0;c<3;c++)inv[12+c]=-(f[12]*inv[c]+f[13]*inv[4+c]+f[14]*inv[8+c]);
    float a[16],b[16];
    for(int r=0;r<4;r++)for(int c=0;c<4;c++){a[4*r+c]=0;for(int k=0;k<4;k++)a[4*r+c]+=m[4*r+k]*inv[4*k+c];}
    for(int r=0;r<4;r++)for(int c=0;c<4;c++){b[4*r+c]=0;for(int k=0;k<4;k++)b[4*r+c]+=a[4*r+k]*to[4*k+c];}
    memcpy(m,b,sizeof b);
}
void fmt_modtrack_kit_point(float p[3]) {
    if(kit_state!=2||!heights)return;
    float m[16]={1,0,0,0, 0,1,0,0, 0,0,1,0, p[0],p[1],p[2],1};
    fmt_modtrack_kit_matrix(m);
    /* on the level's own ground (the heights are in level feet, the grid centred, rows from +z) */
    float half=1023.5f*(float)terrain_spacing, gx=fminf(2046.999f,fmaxf(0,(m[12]+half)/(float)terrain_spacing)), gz=fminf(2046.999f,fmaxf(0,(half-m[14])/(float)terrain_spacing));
    int ix=(int)gx,iz=(int)gz; float fx=gx-(float)ix,fz=gz-(float)iz; const float* h=heights+(size_t)iz*2048+ix;
    p[0]=m[12];p[2]=m[14];p[1]=(h[0]*(1-fx)+h[1]*fx)*(1-fz)+(h[2048]*(1-fx)+h[2049]*fx)*fz;
}
static float funnel_gate[9], funnel_move[2][4]; static float* funnel_points[2]; static uint32_t funnel_count[2]; static int funnel_on;
int fmt_modtrack_funnel(void) { return funnel_on; }
const float* fmt_modtrack_funnel_gate(void) { return funnel_gate; }
const float* fmt_modtrack_funnel_set(int set,uint32_t* vertices,float move[4]) {
    if(!funnel_on||set<0||set>1)return NULL;
    *vertices=funnel_count[set];memcpy(move,funnel_move[set],sizeof funnel_move[set]);return funnel_points[set];
}
static void funnel_clear(void) { for(int k=0;k<2;k++){free(funnel_points[k]);funnel_points[k]=NULL;funnel_count[k]=0;} funnel_on=0; }
/* RXFN v1 (tools/unleashed/funnel.py): every value bounded; 1 on success, 0 on a malformed file (nothing kept) */
static int funnel_read(const uint8_t* d,size_t size) {
    funnel_clear();
    if(size<44+2*20||memcmp(d,"RXFN",4)||fmt_u32(d+4)!=1)return 0;
    for(int i=0;i<9;i++){funnel_gate[i]=fmt_f32(d+8+4*i);if(!isfinite(funnel_gate[i])||fabsf(funnel_gate[i])>100000)return 0;}
    if(fabsf(hypotf(funnel_gate[3],funnel_gate[5])-1)>.01f||funnel_gate[6]<1||funnel_gate[6]>2000||funnel_gate[8]<=0||funnel_gate[8]>1000)return 0;
    size_t at=44;
    for(int k=0;k<2;k++) {
        if(at+20>size){funnel_clear();return 0;}
        for(int i=0;i<4;i++)funnel_move[k][i]=fmt_f32(d+at+4*i);
        uint32_t n=fmt_u32(d+at+16);at+=20;
        float len=sqrtf(funnel_move[k][0]*funnel_move[k][0]+funnel_move[k][1]*funnel_move[k][1]+funnel_move[k][2]*funnel_move[k][2]);
        if(!isfinite(len)||fabsf(len-1)>.01f||!(funnel_move[k][3]>0)||funnel_move[k][3]>200||n>60000||n%3||at+(size_t)n*12>size){funnel_clear();return 0;}
        if(n){funnel_points[k]=malloc((size_t)n*12);if(!funnel_points[k]){funnel_clear();return 0;}}
        for(uint32_t i=0;i<n*3;i++){float f=fmt_f32(d+at+4*i);if(!isfinite(f)||fabsf(f)>100000){funnel_clear();return 0;}funnel_points[k][i]=f;}
        funnel_count[k]=n;at+=(size_t)n*12;
    }
    if(at!=size){funnel_clear();return 0;}
    funnel_on=1;return 1;
}
/* RXPR (UnScenery.MxuPropFile): the movable bales of an imported level. v1: one stock tuff block each (56-byte records); v2: each its
 * own box, the record's half extents after the pose (68 bytes); v3: then the funnel set the block belongs to (72 bytes: 0 none,
 * 1 down, 2 up) */
static uint32_t prop_count; static uint32_t* prop_ids; static uint8_t* prop_shapes; static float* prop_matrices; static float* prop_boxes; static uint8_t* prop_sets;
static void props_clear(void) { free(prop_ids);free(prop_shapes);free(prop_matrices);free(prop_boxes);free(prop_sets);prop_ids=NULL;prop_shapes=NULL;prop_matrices=NULL;prop_boxes=NULL;prop_sets=NULL;prop_count=0; }
static int props_read(const uint8_t* d,size_t size) {
    props_clear();
    if(size<12||memcmp(d,"RXPR",4))return 0;
    uint32_t version=fmt_u32(d+4); size_t rec=version==1?56:version==2?68:version==3?72:0;
    if(!rec)return 0;
    uint32_t n=fmt_u32(d+8);
    if(n>1500||size!=12+(size_t)n*rec)return 0;
    if(!n)return 1;
    prop_ids=malloc(n*4);prop_shapes=malloc(n);prop_matrices=malloc((size_t)n*64);prop_boxes=calloc((size_t)n*3,4);prop_sets=calloc(n,1);
    if(!prop_ids||!prop_shapes||!prop_matrices||!prop_boxes||!prop_sets){props_clear();return 0;}
    for(uint32_t i=0;i<n;i++) {
        const uint8_t* r=d+12+(size_t)i*rec; uint32_t id=fmt_u32(r),shape=fmt_u32(r+4); float* m=prop_matrices+16*i;
        if(id<0x7e000000u||shape!=0){props_clear();return 0;}
        for(int k=0;k<12;k++){float f=fmt_f32(r+8+4*k);if(!isfinite(f)||fabsf(f)>100000){props_clear();return 0;}m[(k/3)*4+k%3]=f;}
        m[3]=m[7]=m[11]=0;m[15]=1;
        for(int row=0;row<3;row++){float l=sqrtf(m[4*row]*m[4*row]+m[4*row+1]*m[4*row+1]+m[4*row+2]*m[4*row+2]);if(fabsf(l-1)>.01f){props_clear();return 0;}}
        /* v2: the half extents (ft) along the pose's rows, 0.1 .. 50 */
        if(version>=2)for(int k=0;k<3;k++){float h=fmt_f32(r+56+4*k);if(!(h>=.1f&&h<=50)){props_clear();return 0;}prop_boxes[3*i+k]=h;}
        if(version>=3){uint32_t set=fmt_u32(r+68);if(set>2){props_clear();return 0;}prop_sets[i]=(uint8_t)set;}
        prop_ids[i]=id;prop_shapes[i]=(uint8_t)shape;
    }
    prop_count=n;return 1;
}
uint32_t fmt_modtrack_props(void) { return prop_count; }
const char* fmt_modtrack_prop_model(uint32_t i,uint32_t* id) {
    static const char* const models[1]={"GL_HayBale_Double"};
    if(i>=prop_count)return NULL;
    *id=prop_ids[i];return models[prop_shapes[i]];
}
int fmt_modtrack_prop_matrix(uint32_t id,float m[16]) {
    if(id<0x7e000000u)return 0;
    for(uint32_t i=0;i<prop_count;i++)if(prop_ids[i]==id){memcpy(m,prop_matrices+16*i,64);return 1;}
    return 0;
}
int fmt_modtrack_prop_funnel(uint32_t id) {
    if(id<0x7e000000u||!prop_sets)return 0;
    for(uint32_t i=0;i<prop_count;i++)if(prop_ids[i]==id)return prop_sets[i];
    return 0;
}
int fmt_modtrack_prop_box(uint32_t id,float half[3]) {
    if(id<0x7e000000u)return 0;
    for(uint32_t i=0;i<prop_count;i++)if(prop_ids[i]==id){if(prop_boxes[3*i]<=0)return 0;memcpy(half,prop_boxes+3*i,12);return 1;}
    return 0;
}
void fmt_modtrack_clear(void) { funnel_clear(); props_clear(); kit_state=0; imported_surface=0; terrain_spacing=2; memset(recoveries,0,sizeof recoveries); memset(lap_gates,0,sizeof lap_gates); free(race_stream);race_stream=NULL;race_size=0; free(heights); heights = NULL; free(surface); surface=NULL; memset(pose,0,sizeof pose); free(collision); collision=NULL; collision_count=collision_world=0; }
float fmt_modtrack_height(uint32_t i) { return heights && i < 2048u*2048u ? heights[i] : 0; }
int fmt_modtrack_open(const char* folder) {
    char path[4096];
    if (!folder || snprintf(path,sizeof path,"%s",folder) >= (int)sizeof path) return -1;
    if(!strstr(path,".rxtrack")) return 0;
    gzFile f=gzopen(path,"rb"); if (!f) return -1;
    uint32_t package[3];
    if(gzread(f,package,12)!=12 || memcmp(package,"RXPK",4) || (package[1]<1 || package[1]>4) || package[2]>65536) { gzclose(f); return -1; }
    char metadata[65536]; if(gzread(f,metadata,package[2])!=(int)package[2]) { gzclose(f); return -1; }
    uint32_t header[4]; float p[6]; float* data=NULL; uint8_t* coll=NULL; uint8_t* surf=NULL; uint32_t chunks=0; int ok=0; uint8_t* race=NULL; uint32_t rsize=0; float gate[10];
    if (gzread(f,header,sizeof header)!=sizeof header || memcmp(header,"RXM1",4) || header[1]!=1 || header[2]!=2048 || (header[3]!=0x40000000u && header[3]!=0x40800000u)) goto done;
    if (gzread(f,p,sizeof p)!=sizeof p) goto done;
    for(int i=0;i<6;i++) if(!isfinite(p[i])) goto done;
    if(p[3]*p[3]+p[5]*p[5]<0.01f) goto done;
    data=malloc(2048u*2048u*sizeof(float)); if(!data) goto done;
    if(gzread(f,data,2048u*2048u*sizeof(float))!=2048u*2048u*sizeof(float)) goto done;
    if(package[1]>=2) {
        uint32_t section[2]; char scratch[8192];
        if(gzread(f,section,8)!=8 || memcmp(section,"SCNE",4) || section[1]<8 || section[1]>128u*1024u*1024u) goto done;
        uint32_t left=section[1];
        while(left) { unsigned count=left>sizeof scratch?sizeof scratch:left; if(gzread(f,scratch,count)!=(int)count) goto done; left-=count; }
        if(gzread(f,section,8)!=8 || memcmp(section,"COLL",4) || section[1]<12 || section[1]>32u*1024u*1024u) goto done;
        coll=malloc(section[1]);if(!coll || gzread(f,coll,section[1])!=(int)section[1]) goto done;
        uint32_t version;memcpy(&version,coll+4,4);memcpy(&chunks,coll+8,4);
        if(memcmp(coll,"RXCO",4)||(version!=1&&version!=2)||chunks>10000) goto done;
        size_t offset=12;
        for(uint32_t chunk=0;chunk<chunks;chunk++) {
            uint32_t count;if(offset+4>section[1])goto done;memcpy(&count,coll+offset,4);offset+=4;
            if(!count || count>48000 || count%3 || offset+(size_t)count*12>section[1])goto done;
            for(uint32_t k=0;k<count*3;k++){float value;memcpy(&value,coll+offset+4*k,4);if(!isfinite(value)||fabsf(value)>100000)goto done;}
            offset+=(size_t)count*12;
            if(version==2) {
                if(offset+(size_t)count*16>section[1])goto done;
                for(uint32_t k=0;k<count*4;k++){float v;memcpy(&v,coll+offset+4*k,4);if(!isfinite(v)||fabsf(v)>100000||(k%4==3&&v!=0&&v!=1))goto done;}
                offset+=(size_t)count*16;
            }
        }
        if(offset!=section[1])goto done;
    }
    if(package[1]>=3) {
        uint32_t section[2], h[3];
        if(gzread(f,section,8)!=8 || memcmp(section,"SURF",4) || section[1]!=12+2048u*2048u*4u) goto done;
        if(gzread(f,h,12)!=12 || memcmp(h,"RXSM",4) || h[1]!=1 || h[2]!=2048) goto done;
        surf=malloc(2048u*2048u*4u);if(!surf || gzread(f,surf,2048u*2048u*4u)!=2048u*2048u*4u)goto done;
        for(uint32_t i=0;i<2048u*2048u;i++)if((uint32_t)surf[4*i]+surf[4*i+1]+surf[4*i+2]>255)goto done;
    }
    if(package[1]>=4) {
        uint32_t section[2],h[3]; char scratch[8192];
        if(gzread(f,section,8)!=8 || memcmp(section,"COLR",4) || section[1]!=12+2048u*2048u*4u) goto done;
        if(gzread(f,h,12)!=12 || memcmp(h,"RXCM",4) || h[1]!=1 || h[2]!=2048) goto done;
        uint32_t left=2048u*2048u*4u;
        while(left) { unsigned count=left>sizeof scratch?sizeof scratch:left; if(gzread(f,scratch,count)!=(int)count) goto done; left-=count; }
    }
    int next=gzgetc(f);
    if(next!=-1) {
        uint32_t section[2]; ((uint8_t*)section)[0]=(uint8_t)next;
        if(gzread(f,(uint8_t*)section+1,7)!=7 || memcmp(section,"RACE",4) || section[1]<100 || section[1]>164000)goto done;
        uint8_t* payload=malloc(section[1]);
        if(!payload)goto done;
        int valid=gzread(f,payload,section[1])==(int)section[1] && build_race(payload,section[1],&race,&rsize,gate);
        free(payload);if(!valid || gzgetc(f)!=-1)goto done;
    }
    if(!gzeof(f))goto done;
    for(uint32_t i=0;i<2048u*2048u;i++) if(!isfinite(data[i]) || fabsf(data[i])>100000) goto done;
    fmt_modtrack_clear();terrain_spacing=header[3]==0x40800000u?4:2;race_stream=race;race=NULL;race_size=rsize;if(rsize)memcpy(race_gate,gate,sizeof gate); surface=surf;surf=NULL; heights=data; data=NULL; collision=coll;coll=NULL;collision_count=chunks; memcpy(pose,p,sizeof pose); ok=1;
 done: free(race); free(surf); free(coll); free(data); gzclose(f); return ok?1:-1;
}
/* Imported library terrain is resolved through the normal VFS (loose files or
 * RXAR). It shares the portable terrain implementation with experimental tracks,
 * but never mounts a mod or changes the session's content identity. */
int fmt_imported_terrain_open(const fmt_vfs* vfs, const char* level) {
    char path[512]; fmt_buf terrain={0}, coll={0}, surf={0}, race={0}; uint8_t* built_race=NULL; uint32_t built_size=0; float gate[10]; int result=-1;
    if(!level || strncmp(level,"UNL_",4)) return 0;
    for(const char* p=level;*p;p++) if(!((*p>='A'&&*p<='Z')||(*p>='a'&&*p<='z')||(*p>='0'&&*p<='9')||*p=='_'))return -1;
    snprintf(path,sizeof path,"Assets/unleashed/%s/terrain.rxheight",level);
    if(fmt_vfs_size(vfs,path)!=40+2048u*2048u*4u || fmt_vfs_read_file(vfs,path,&terrain)<0)goto done;
    const uint8_t* t=terrain.data;float spacing=fmt_f32(t+12);
    if(memcmp(t,"RXM1",4)||fmt_u32(t+4)!=1||fmt_u32(t+8)!=2048||(spacing!=2&&spacing!=4&&spacing!=8&&spacing!=16))goto done;
    for(size_t i=16;i<terrain.size;i+=4)if(!isfinite(fmt_f32(t+i))||fabsf(fmt_f32(t+i))>100000)goto done;
    if(hypotf(fmt_f32(t+28),fmt_f32(t+36))<.01f)goto done;
    snprintf(path,sizeof path,"Assets/unleashed/%s/collision.rxcollision",level);
    int64_t size=fmt_vfs_size(vfs,path);
    if(size<12||size>32*1024*1024||fmt_vfs_read_file(vfs,path,&coll)<0)goto done;
    if(memcmp(coll.data,"RXCO",4)||fmt_u32(coll.data+4)!=1)goto done;
    uint32_t chunks=fmt_u32(coll.data+8);size_t offset=12;
    if(chunks>10000)goto done;
    for(uint32_t i=0;i<chunks;i++) {
        if(offset+4>coll.size)goto done;
        uint32_t count=fmt_u32(coll.data+offset);offset+=4;
        if(!count||count>48000||count%3||offset+(size_t)count*12>coll.size)goto done;
        for(uint32_t k=0;k<count*3;k++){float f=fmt_f32(coll.data+offset+4*k);if(!isfinite(f)||fabsf(f)>100000)goto done;}
        offset+=(size_t)count*12;
    }
    if(offset!=coll.size)goto done;
    snprintf(path,sizeof path,"Assets/unleashed/%s/surface.rxsurface",level);
    if(fmt_vfs_size(vfs,path)>0) {
        if(fmt_vfs_size(vfs,path)!=12+2048u*2048u*4u||fmt_vfs_read_file(vfs,path,&surf)<0)goto done;
        if(memcmp(surf.data,"RXSM",4)||fmt_u32(surf.data+4)!=1||fmt_u32(surf.data+8)!=2048)goto done;
        for(size_t i=12;i<surf.size;i+=4)if((unsigned)surf.data[i]+surf.data[i+1]+surf.data[i+2]>255)goto done;
        memmove(surf.data,surf.data+12,2048u*2048u*4u);
    }
    snprintf(path,sizeof path,"Assets/unleashed/%s/race.rxrace",level);
    if(fmt_vfs_size(vfs,path)>0) {
        if(fmt_vfs_size(vfs,path)>200000||fmt_vfs_read_file(vfs,path,&race)<0||!build_race(race.data,(uint32_t)race.size,&built_race,&built_size,gate))goto done;
    }
    /* Optional: where the level's own start gate stood (RXSG v1: position, riding direction). */
    float kit[6];int has_kit=0;
    snprintf(path,sizeof path,"Assets/unleashed/%s/startgate.rxgate",level);
    if(fmt_vfs_size(vfs,path)>0) {
        fmt_buf g={0};
        if(fmt_vfs_size(vfs,path)!=32||fmt_vfs_read_file(vfs,path,&g)<0)goto done;
        int ok=!memcmp(g.data,"RXSG",4)&&fmt_u32(g.data+4)==1;
        for(int i=0;i<6&&ok;i++){kit[i]=fmt_f32(g.data+8+4*i);ok=isfinite(kit[i])&&fabsf(kit[i])<100000;}
        ok=ok&&fabsf(hypotf(kit[3],kit[5])-1)<.01f&&fabsf(kit[4])<.01f;
        fmt_buf_free(&g);if(!ok)goto done;
        has_kit=1;
    }
    fmt_buf fn={0};
    snprintf(path,sizeof path,"Assets/unleashed/%s/funnel.rxfunnel",level);
    if(fmt_vfs_size(vfs,path)>0 && (fmt_vfs_size(vfs,path)>2000000||fmt_vfs_read_file(vfs,path,&fn)<0))goto done;
    fmt_buf pr={0};
    snprintf(path,sizeof path,"Assets/unleashed/%s/props.rxprops",level);
    if(fmt_vfs_size(vfs,path)>0 && (fmt_vfs_size(vfs,path)>200000||fmt_vfs_read_file(vfs,path,&pr)<0)){fmt_buf_free(&fn);goto done;}
    float* data=malloc(2048u*2048u*4u);if(!data){fmt_buf_free(&fn);fmt_buf_free(&pr);goto done;}
    memcpy(data,t+40,2048u*2048u*4u);
    fmt_modtrack_clear();
    if(fn.data){int ok=funnel_read(fn.data,fn.size);fmt_buf_free(&fn);if(!ok){fmt_buf_free(&pr);free(data);goto done;}}
    if(pr.data){int ok=props_read(pr.data,pr.size);fmt_buf_free(&pr);if(!ok){free(data);goto done;}}
    if(has_kit){memcpy(kit_pose,kit,sizeof kit);kit_state=1;}imported_surface=1;surface=surf.data;surf.data=NULL;heights=data;terrain_spacing=(int)spacing;memcpy(pose,t+16,sizeof pose);
    race_stream=built_race;built_race=NULL;race_size=built_size;if(built_size)memcpy(race_gate,gate,sizeof gate);
    collision=coll.data;coll.data=NULL;collision_count=chunks;result=1;
 done:
    free(built_race);fmt_buf_free(&race);fmt_buf_free(&terrain);fmt_buf_free(&coll);fmt_buf_free(&surf);
    if(result<0)fmt_fail("invalid imported terrain for %s",level);
    return result;
}

void fmt_modtrack_start(float out[16]) {
    float length=sqrtf(pose[3]*pose[3]+pose[5]*pose[5]), x=pose[3]/length,z=pose[5]/length;
    memset(out,0,16*sizeof(float)); out[0]=z;out[2]=-x;out[5]=1;out[8]=x;out[10]=z;out[15]=1;
    out[12]=pose[0];out[13]=pose[1];out[14]=pose[2];
}

int fmt_modtrack_collision_claim(uint32_t world) { if(!collision || collision_world==world)return 0;collision_world=world;return 1; }
uint32_t fmt_modtrack_collision_count(void) { return collision_count; }
const float* fmt_modtrack_collision_chunk(uint32_t index,uint32_t* vertices) {
    if(!collision||index>=collision_count)return NULL;
    size_t offset=12;uint32_t count=0;
    for(uint32_t k=0;k<=index;k++){memcpy(&count,collision+offset,4);offset+=4;if(k!=index)offset+=(size_t)count*(collision[4]==2?28:12);}
    *vertices=count;return (const float*)(collision+offset);
}

void fmt_modtrack_softness(uint32_t x,uint32_t z,float out[3]) {
    if(!surface || x>=2048 || z>=2048){out[0]=out[1]=out[2]=1;return;}
    const uint8_t* p=surface+4*(z*2048+x);float grass=p[0]/255.f,rock=p[2]/255.f;
    out[0]=.85f*(1-grass-rock)+(imported_surface && p[3]==255?.85f:.30f)*grass+.05f*rock;
    out[1]=.65f*(1-grass-rock)+(imported_surface && p[3]==255?.65f:.25f)*grass+.05f*rock;out[2]=1;
}

const float* fmt_modtrack_collision_anchors(uint32_t index) {
    uint32_t count;const float* points=fmt_modtrack_collision_chunk(index,&count);
    return points && collision[4]==2 ? points+count*3 : NULL;
}
void fmt_modtrack_scale_point(const float* point,const float* anchor,float scale,float out[3]) {
    for(int k=0;k<3;k++)out[k]=anchor && anchor[3]==1 ? point[k]+anchor[k]*(scale-1) : point[k]*scale;
}

/* Translate the bounded, portable RXRA route to an in-memory stream for the
 * original Reflex parser. This is not stored in or resolved from a database. */
typedef struct { uint8_t* data; uint32_t pos; } race_writer;
static void rw_u(race_writer* w,uint32_t v) { v=__builtin_bswap32(v);memcpy(w->data+w->pos,&v,4);w->pos+=4; }
static void rw_f(race_writer* w,float f) { uint32_t v;memcpy(&v,&f,4);rw_u(w,v); }
static void rw_tag(race_writer* w,uint32_t t,uint32_t n) { rw_u(w,t);rw_u(w,n); }
static void rw_word(race_writer* w,uint32_t t,uint32_t v) { rw_tag(w,t,4);rw_u(w,v); }
static void rw_float(race_writer* w,uint32_t t,float v) { rw_tag(w,t,4);rw_f(w,v); }
static void rw_vec(race_writer* w,uint32_t t,float x,float y,float z) { rw_tag(w,t,12);rw_f(w,x);rw_f(w,y);rw_f(w,z); }
static void rw_grid(race_writer* w,uint32_t t,uint32_t v) { rw_tag(w,t,136);rw_u(w,8);rw_u(w,4);for(int i=0;i<32;i++)rw_u(w,v); }
static void rw_marker(race_writer* w,uint32_t t,const float* p,const float* d,float width,uint32_t sec,uint32_t node) {
    rw_tag(w,t,48);
    rw_f(w,p[0]);rw_f(w,5001);rw_f(w,p[2]);rw_u(w,0);
    rw_f(w,d[0]);rw_f(w,0);rw_f(w,d[2]);rw_u(w,0);
    rw_f(w,width);rw_u(w,0x01000000); /* enabled byte is not byte-swapped by the native reader */
    rw_u(w,sec);rw_u(w,node);
}
static float route_length(const float* p,uint32_t n,uint32_t k) {
    float total=0;for(uint32_t i=1;i<n;i++)total+=hypotf(p[k*i]-p[k*i-k],p[k*i+2]-p[k*i-k+2]);return total;
}
/* One section's nodes: forward direction, segment length and edge points (e: 7 floats a node, left x z, right x z, direction x z,
 * length), the corner corrections below applied, and the section's length summed. The first node's previous point is first_prev
 * (NULL: none); the last node is the junction where the section joins the next one: its edges are those of the next section's
 * first node (previous point last_prev, direction end0 -> end1). seam0 / seam_end: edge points (4 floats) that the first / last node
 * take over exactly, so that a branch's ends meet the lap sections it leaves and rejoins without a gap; the last one stays fixed. */
static int route_edges(const float* p,uint32_t count,uint32_t k,const float* first_prev,const float* last_prev,const float* end0,const float* end1,
                       const float* seam0,const float* seam_end,float* e,float* length) {
    for(uint32_t i=0;i<count;i++) {
        const float* q=p+k*i; const float* next=i+1<count?q+k:q;
        float dx=next[0]-q[0],dz=next[2]-q[2],len=hypotf(dx,dz);
        if(i+1==count){dx=end1[0]-end0[0];dz=end1[2]-end0[2];}
        float norm=hypotf(dx,dz);if(norm<.001f)return 0;dx/=norm;dz/=norm;
        const float* prev=i?q-k:(first_prev?first_prev:q);
        if(i+1==count)prev=last_prev;
        float px=q[0]-prev[0],pz=q[2]-prev[2],pn=hypotf(px,pz);
        float ex=dx+(pn>.001f?px/pn:dx),ez=dz+(pn>.001f?pz/pn:dz),en=hypotf(ex,ez);
        if(en<.001f){ex=dx;ez=dz;}else{ex/=en;ez/=en;}
        float* o=e+7*i;
        /* Reflex's left/right edge winding: left = (-forward.z, forward.x). */
        const float h=q[3]*.5f; /* v1: (e * w) * .5 == e * (w * .5) exactly, the same bits as before */
        o[0]=q[0]-ez*h;o[1]=q[2]+ex*h;o[2]=q[0]+ez*h;o[3]=q[2]-ex*h;o[4]=dx;o[5]=dz;o[6]=len;
        /* v3: the edge points as authored. Rebuilt from the line's direction and a width, an edge left the authored one at every
         * corner: a spike into the track at a square corner's inside, a bulge where the cross-sections are skewed. */
        if(k==8)memcpy(o,q+3,4*sizeof(float));
    }
    if(seam0)memcpy(e,seam0,4*sizeof(float));
    if(seam_end)memcpy(e+7*(count-1),seam_end,4*sizeof(float));
    /* A corner tighter than half the track's width folds its inner edge back on itself: the segment then contains no position at
     * all (race_track.c rx_track_segment_contains: every side must agree), and a rider on the racing line reads OFF TRACK through
     * the corner. The inner edge stays at the apex instead while it would run backwards: an edge of two identical points does not
     * limit a segment (the native tracks' forks and joins), so the corner becomes a fan of segments around the apex.
     * The same for an edge that still runs forwards but turns back against the segment's start or end edge (a reflex corner of the
     * quad): containment is the four sides' half planes, so a concave quad loses the part behind the extended edge, and an inner
     * edge sliced nearly sideways cut a hole across the whole width (Denver, lap 3953-3993: every line read off track). */
    for(uint32_t i=0;i+1<count;i++) {
        float* o=e+7*i; float* nx=o+7;
        if(seam_end&&i+2==count)break; /* a branch's last edge is the lap's: moving it would open a gap at the join */
        for(int d=0;d<4;d+=2) {
            const int c=2-d; /* the other side's points: the start edge runs c -> d, the end edge d -> c (left), the reverse on the right */
            if(nx[c]==o[c]&&nx[c+1]==o[c+1])continue; /* the other side is the apex already: two point edges would not limit the segment */
            float ex=nx[d]-o[d],ez=nx[d+1]-o[d+1];
            float sx=o[d]-o[c],sz=o[d+1]-o[c+1],tx=nx[c]-nx[d],tz=nx[c+1]-nx[d+1];
            float turn=d?-1.f:1.f; /* the quad runs L(a) L(b) R(b) R(a): its corners turn clockwise, negative cross products */
            /* Not where the route itself doubles back (a node's direction against its neighbour's: Unleashed SM03's scribbled
             * lines): there the folded quads overlap each other, and trimming them opened gaps on the centre line. */
            int doubles=(i&&o[4]*o[-3]+o[5]*o[-2]<=0)||o[4]*nx[4]+o[5]*nx[5]<=0;
            int reflex=!doubles&&(turn*(sx*ez-sz*ex)>0||turn*(ex*tz-ez*tx)>0);
            if(ex*o[4]+ez*o[5]<.05f||reflex){nx[d]=o[d];nx[d+1]=o[d+1];}
        }
    }
    /* A rider passing the apex crosses the whole fan within a few units, but the advance to the rider's segment (race_rules.c, 90 units
     * ahead of the rider's node) counts the fan's centre lengths: a hairpin's fan (Denver, lap 208-314) stalled the rider's node at the corner's
     * entry, and 450 units on the off-track rule reset the rider back to it. A fan segment is measured on the line FAN_LINE units off
     * the apex instead (the corner's shortest path), so a fan fits the window; section lengths and remaining distances follow.
     * v3's authored inner edges round a corner on a few short steps instead of one apex point, and stalled the node the same way: there
     * every segment is at most its shorter edge's length plus that turn (the same line, FAN_LINE units inside the shorter edge). */
    enum { FAN_LINE=6 };
    for(uint32_t i=0;i+1<count;i++) {
        float* o=e+7*i; const float* nx=o+7;
        for(int d=0;d<4;d+=2) {
            const int apex=nx[d]==o[d]&&nx[d+1]==o[d+1];
            if((nx[2-d]==o[2-d]&&nx[3-d]==o[3-d])||(k!=8&&!apex))continue;
            float ax=o[2-d]-o[d],az=o[3-d]-o[d+1],bx=nx[2-d]-nx[d],bz=nx[3-d]-nx[d+1],an=hypotf(ax,az),bn=hypotf(bx,bz);
            if(an>.001f&&bn>.001f)o[6]=fminf(o[6],hypotf(nx[d]-o[d],nx[d+1]-o[d+1])+hypotf(ax/an-bx/bn,az/an-bz/bn)*FAN_LINE);
        }
    }
    *length=0;for(uint32_t i=0;i<count;i++)*length+=e[7*i+6];
    return 1;
}
static int race_point_ok(const float* q,uint32_t k) {
    const float w=k==5?q[3]:hypotf(q[5]-q[3],q[6]-q[4]);
    if(w<6||w>300)return 0;
    /* v3: the line runs between its two edge points */
    if(k==8&&hypotf((q[3]+q[5])*.5f-q[0],(q[4]+q[6])*.5f-q[2])>w*.5f)return 0;
    return q[k-1]>=1&&q[k-1]<=200;
}
static int race_floats_ok(const float* f,uint32_t count) {
    for(uint32_t i=0;i<count;i++)if(!isfinite(f[i])||fabsf(f[i])>100000)return 0;
    return 1;
}
/* RXRA: 'RXRA', u32 version (1, 3), u32 kind, u32 n, u32 m, the two gates (20 f32), the lap (n points) and the lead (m points); a point
 * is x y z width speed (v1) or x y z, left edge x z, right edge x z, speed (v3, the authored edge points; left is (-forward.z,
 * forward.x)). v2 (half widths) was never released. v3 may end with alternative branches of the lap:
 * u32 count (0..8), then per branch u32 from, u32 to (the lap nodes where it leaves and rejoins), u32 c (2..4096), c points (the first
 * on lap[from], the last on lap[to]). A branch that spans the finish (from >= to) is left out: no finish line on it to count the lap.
 *
 * Sections of the stream: 0 the lap from the finish line, 1 the lead (start chute), then the lap's other pieces (the lap is cut at
 * every fork and join), then the branches, then one approach per branch. A lap piece's next list is the following piece, then the
 * branches that leave at its end; its previous list the piece before (the lead for piece 0), then the branches that join at its
 * start. A branch's next list is the piece it joins, its previous list its approach: a copy of the lap's last ~100 units before
 * the fork, whose next list is the branch, then the lap piece after the fork. The native walks need that shape:
 * rx_track_distance_between, rx_rule_backwards_distance and rx_offtrack_count_markers follow only next[0] until they meet their
 * target (for ever when they cannot reach it), the rider's own segment; they start at a segment found from it, ahead through
 * next[0] or behind through prev[0]. So every section's prev[0] must lead back to it through next[0]: a branch found "behind" in
 * the lap piece before its fork could not (that piece's next[0] is the lap), its approach does. The approach is never ridden: no
 * section leads into it, it is flagged as a side section (+0x118 bit 1: no nearest-node search, no re-sync) with no AI lanes (no
 * override spline). The human rider follows next[0] (the lap) at a fork; RuleTrackAdvance's re-sync (for 450 units after a section
 * change whose prev[0] forks, over the first ~170 units of every section) moves it onto the branch its vehicle is on, and back:
 * the approach forks too, so the re-sync also runs on a branch. A branch's remaining distances are scaled into the lap's between
 * its two ends, so the lap gate's quarters and the race positions run on as on the lap. */
static int build_race(const uint8_t* data,uint32_t size,uint8_t** out,uint32_t* bytes,float gate[10]) {
    if(size<100||memcmp(data,"RXRA",4))return 0;
    uint32_t h[4];memcpy(h,data+4,16);
    const uint32_t n=h[2],m=h[3],k=h[0]==3?8:5,base=100+4*k*(n+m);
    if((h[0]!=1&&h[0]!=3)||h[1]>1||n<10||m<2||n>4096||m>4096||(h[0]==1?size!=base:size<base))return 0;
    const float* g=(const float*)(data+20);const float* lap=(const float*)(data+100);const float* lead=lap+k*n;
    if(!race_floats_ok(g,20+k*(n+m)))return 0;
    for(int i=0;i<2;i++)if(g[10*i+9]<10||g[10*i+9]>300||fabsf(hypotf(g[10*i+3],g[10*i+5])-1)>.01f)return 0;
    for(uint32_t i=0;i<n+m;i++)if(!race_point_ok(lap+k*i,k))return 0;
    if(hypotf(lap[0]-lap[k*(n-1)],lap[2]-lap[k*(n-1)+2])>.1f || hypotf(lap[0]-lead[k*(m-1)],lap[2]-lead[k*(m-1)+2])>.1f)return 0;
    if(route_length(lap,n,k)<100||route_length(lead,m,k)<1)return 0;
    struct { uint32_t from,to,count,sec,fork,join; const float* p; } br[8]; uint32_t nb=0,extra=0;
    if(size>base) {
        uint32_t pos=base,count;
        if(size-pos<4)return 0;
        memcpy(&count,data+pos,4);pos+=4;if(count>8)return 0;
        for(uint32_t b=0;b<count;b++) {
            uint32_t bh[3];if(size-pos<12)return 0;
            memcpy(bh,data+pos,12);pos+=12;
            if(bh[0]>=n||bh[1]>=n||bh[0]==bh[1]||bh[2]<2||bh[2]>4096||(size-pos)/(4*k)<bh[2])return 0;
            const float* p=(const float*)(data+pos);pos+=4*k*bh[2];
            if(!race_floats_ok(p,k*bh[2]))return 0;
            for(uint32_t i=0;i<bh[2];i++)if(!race_point_ok(p+k*i,k))return 0;
            const float *a=lap+k*bh[0],*z=lap+k*bh[1],*e=p+k*(bh[2]-1);
            if(hypotf(p[0]-a[0],p[2]-a[2])>.1f||hypotf(e[0]-z[0],e[2]-z[2])>.1f||route_length(p,bh[2],k)<1)return 0;
            uint32_t from=bh[0]==n-1?0:bh[0],to=bh[1]==0?n-1:bh[1],c=bh[2]; /* lap[n-1] is lap[0]: the finish */
            if(from>=to)continue;
            /* Points the branch shares with the lap (the same line, Unleashed MC06: 150 units) are the lap's: the fork is where they part.
             * Shared, both paths' segments hold a rider alike, and the re-sync (the first ~170 units of each section) could settle on the
             * wrong one just before they part. */
            while(c>2&&from+1<to&&hypotf(p[k]-lap[k*(from+1)],p[k+2]-lap[k*(from+1)+2])<=.1f){p+=k;c--;from++;}
            while(c>2&&to-1>from&&hypotf(p[k*(c-2)]-lap[k*(to-1)],p[k*(c-2)+2]-lap[k*(to-1)+2])<=.1f){c--;to--;}
            br[nb].from=from;br[nb].to=to;br[nb].count=c;br[nb].p=p;extra+=c;nb++;
        }
        if(pos!=size)return 0;
    }
    /* The lap's pieces: cut at every fork and join (cut[0] = 0 .. cut[pieces] = n - 1). */
    uint32_t cut[18],pieces=0;cut[pieces++]=0;
    for(uint32_t b=0;b<nb;b++)for(int j=0;j<2;j++) {
        const uint32_t c=j?br[b].to%(n-1):br[b].from;
        if(!c)continue;
        uint32_t i=pieces;while(i>1&&cut[i-1]>c)i--;
        if(cut[i-1]==c)continue;
        memmove(cut+i+1,cut+i,(pieces-i)*sizeof *cut);cut[i]=c;pieces++;
    }
    cut[pieces]=n-1;
    #define PIECE_SEC(j) ((j)?(j)+1:0)
    uint32_t approach[8],approach_nodes=0;
    for(uint32_t b=0;b<nb;b++) {
        br[b].sec=pieces+1+b;
        for(uint32_t j=0;j<pieces;j++){if(cut[j+1]==(br[b].from?br[b].from:n-1))br[b].fork=j;if(cut[j]==br[b].to%(n-1))br[b].join=j;}
        approach[b]=br[b].from?br[b].from:n-1;
    }
    /* Each node's forward direction, segment length and edge points first: the edges are corrected, and the corrections change the
     * segment lengths that the section and route lengths below are summed from. */
    float* edges=malloc(((size_t)n+m+extra)*7*sizeof(float));float lengths[2];
    if(!edges)return 0;
    float *lap_e=edges,*lead_e=edges+7*(size_t)n,*br_e=lead_e+7*(size_t)m,br_len[8];
    const float* before=lap+k*(n-2);
    if(!route_edges(lap,n,k,before,before,lap,lap+k,NULL,NULL,lap_e,&lengths[0])||!route_edges(lead,m,k,NULL,before,lap,lap+k,NULL,NULL,lead_e,&lengths[1])){free(edges);return 0;}
    for(uint32_t b=0,at=0;b<nb;at+=br[b].count,b++) {
        const uint32_t from=br[b].from,join=br[b].to%(n-1);
        if(!route_edges(br[b].p,br[b].count,k,lap+k*(from?from-1:n-2),lap+k*(join?join-1:n-2),lap+k*join,lap+k*(join+1),
                        lap_e+7*(from?from:n-1),lap_e+7*join,br_e+7*at,&br_len[b])){free(edges);return 0;}
    }
    float* rem=malloc((size_t)n*sizeof(float));
    if(!rem){free(edges);return 0;}
    {float r=lengths[0];for(uint32_t i=0;i<n;i++){rem[i]=fmaxf(0,r);r-=lap_e[7*i+6];}}
    /* an approach: the lap nodes up to ~100 units before the fork (at least one segment, within the fork's lap piece) */
    for(uint32_t b=0;b<nb;b++) {
        const uint32_t end=approach[b];float back=0;
        while(approach[b]>cut[br[b].fork]&&(approach[b]==end||back<100))back+=lap_e[7*--approach[b]+6];
        approach_nodes+=end-approach[b]+1;
    }
    const uint32_t sections=2+(pieces-1)+2*nb,nodes=n+m+(pieces-1)+extra+approach_nodes;
    race_writer w={malloc(nodes*1800u+sections*1024u+8192u),0};if(!w.data){free(edges);free(rem);return 0;}
    rw_u(&w,nodes);rw_u(&w,sections);rw_u(&w,nb?3*sections:4);rw_u(&w,nb?3*sections:4);
    rw_word(&w,0x1f,h[1]);
    float extent=2047;
    for(uint32_t i=0;i<n+m;i++)extent=fmaxf(extent,fmaxf(fabsf(lap[k*i]),fabsf(lap[k*i+2]))+100);
    for(uint32_t b=0;b<nb;b++)for(uint32_t i=0;i<br[b].count;i++)extent=fmaxf(extent,fmaxf(fabsf(br[b].p[k*i]),fabsf(br[b].p[k*i+2]))+100);
    rw_vec(&w,1,extent,5001,extent);rw_vec(&w,2,-extent,-1000,-extent);rw_vec(&w,3,2*extent,6001,2*extent);

    rw_word(&w,7,1); /* Start chute arms the lap clock; it is not a completed lap. */
    rw_float(&w,4,lengths[1]);rw_float(&w,5,lengths[0]);
    rw_marker(&w,9,lap,g+13,k==5?lap[3]:hypotf(lap[5]-lap[3],lap[6]-lap[4]),PIECE_SEC(pieces-1),n-1-cut[pieces-1]); /* finish */
    rw_marker(&w,8,lead,g+3,k==5?lead[3]:hypotf(lead[5]-lead[3],lead[6]-lead[4]),1,0); /* start */
    for(uint32_t s=0;s<sections;s++) {
        /* s: 0 lap piece 0, 1 lead, 2 .. pieces lap pieces 1 .., then the branches, then their approaches */
        const uint32_t piece=s==0?0:s<=pieces?s-1:~0u,b=s>pieces&&s<=pieces+nb?s-pieces-1:~0u,a=s>pieces+nb?s-pieces-nb-1:~0u;
        uint32_t next[9],prev[10],nn=0,np=0;
        float length;
        if(s==1){next[nn++]=0;length=lengths[1];}
        else if(b!=~0u){next[nn++]=PIECE_SEC(br[b].join);prev[np++]=pieces+nb+1+b;length=br_len[b];}
        else if(a!=~0u){
            next[nn++]=br[a].sec;next[nn++]=PIECE_SEC((br[a].fork+1)%pieces);
            const uint32_t end=br[a].from?br[a].from:n-1;length=0;for(uint32_t i=approach[a];i<end;i++)length+=lap_e[7*i+6];
        }
        else {
            next[nn++]=PIECE_SEC((piece+1)%pieces);prev[np++]=PIECE_SEC((piece+pieces-1)%pieces);
            if(!piece)prev[np++]=1;
            for(uint32_t c=0;c<nb;c++){if(br[c].fork==piece)next[nn++]=br[c].sec;if(br[c].join==piece)prev[np++]=br[c].sec;}
            length=lengths[0];
            if(pieces>1){length=0;for(uint32_t i=cut[piece];i<cut[piece+1];i++)length+=lap_e[7*i+6];}
        }
        rw_tag(&w,11,0);rw_float(&w,13,length);rw_word(&w,17,s==1?4:a!=~0u?2:0);
        rw_grid(&w,0x13,a!=~0u?0:195); /* enabled class/lane choices, as native authored sections; bit 1: at a fork an AI takes each next
         * section in turn at even odds, else the first (race_math.c rx_race_choose_section): one branch one time in four */
        rw_word(&w,12,nn);for(uint32_t j=0;j<nn;j++){rw_tag(&w,14,8);rw_u(&w,j);rw_u(&w,next[j]);}
        rw_word(&w,15,np);for(uint32_t j=0;j<np;j++){rw_tag(&w,16,8);rw_u(&w,j);rw_u(&w,prev[j]);}
        const float* p;const float* e;uint32_t first,count;float from_rem=0,to_rem=0,remaining=length;
        if(s==1){p=lead;e=lead_e;first=0;count=m;}
        else if(b!=~0u){
            uint32_t at=0;for(uint32_t c=0;c<b;c++)at+=br[c].count;
            p=br[b].p;e=br_e+7*at;first=0;count=br[b].count;from_rem=rem[br[b].from];to_rem=rem[br[b].to];
        }
        else if(a!=~0u){p=lap;e=lap_e;first=approach[a];count=(br[a].from?br[a].from:n-1)-first+1;}
        else {p=lap;e=lap_e;first=cut[piece];count=cut[piece+1]-first+1;}
        for(uint32_t i=first;i<first+count;i++) {
            const float* q=p+k*i; const float* o=e+7*i;
            const int end=i+1==first+count;
            rw_tag(&w,20,0);rw_vec(&w,21,q[0],q[1],q[2]);
            rw_vec(&w,22,o[0],q[1],o[1]);
            rw_vec(&w,23,o[2],q[1],o[3]);
            /* a lap piece's last node is the next piece's first: no segment of its own */
            rw_vec(&w,26,o[4],0,o[5]);rw_float(&w,24,end?0.f:o[6]);
            rw_float(&w,25,b!=~0u?fmaxf(0,to_rem+(from_rem-to_rem)*(remaining/length)):s==1?fmaxf(0,remaining):rem[i]);
            rw_grid(&w,0x1c,264);/* The line speed (node +0xe8): -1 is "none", the AI then rides at what its own cornering allows. 45 is the converters'
             * placeholder, not an authored speed: as a limit it held every rider to 45 units/s on the straights too (laps a third slower). */
            float speed=q[k-1]==45.f?-1.f:fminf(90,q[k-1]);uint32_t bits;memcpy(&bits,&speed,4);rw_grid(&w,0x1d,bits);
            remaining-=o[6];
        }
    }
    #undef PIECE_SEC
    free(edges);free(rem);
    memcpy(gate,g,40);*out=w.data;*bytes=w.pos;return 1;
}

int fmt_modtrack_lap_gate(uint32_t driver,int laps,float fraction) {
    if(laps<0) {
        for(int i=0;i<32;i++)if(lap_gates[i].driver==driver)lap_gates[i].driver=0;
        return 1; /* the first finish crossing only arms the clock */
    }
    for(int i=0;i<32;i++)if(lap_gates[i].driver==driver || !lap_gates[i].driver) {
        if(lap_gates[i].driver!=driver || lap_gates[i].lap!=laps){lap_gates[i].driver=driver;lap_gates[i].lap=laps;lap_gates[i].sector=0;}
        int sector=lap_gates[i].sector;
        if(sector<3 && fraction>=(sector+1)*.25f && fraction<(sector+1)*.25f+.15f)lap_gates[i].sector++;
        return lap_gates[i].sector==3;
    }
    return 0;
}

int fmt_modtrack_recovery_retry(uint32_t driver,uint32_t node,float time) {
    for(int i=0;i<32;i++)if(recoveries[i].driver==driver || !recoveries[i].driver) {
        /* Adjacent nodes can alternate while a bike is trapped on a jump lip.
         * A sustained interval without another crash, rather than a node change,
         * ends this recovery sequence. */
        if(recoveries[i].driver!=driver || time<recoveries[i].time || time-recoveries[i].time>8.f)recoveries[i].attempts=0;
        recoveries[i].driver=driver;recoveries[i].node=node;recoveries[i].time=time;
        return ++recoveries[i].attempts>=3;
    }
    return 0;
}

float fmt_modtrack_ride_height(float x,float z,float source_y,float terrain_y,float scale) {
    float best=terrain_y,distance=fabsf(terrain_y-source_y);
    for(uint32_t chunk=0;chunk<collision_count;chunk++) {
        uint32_t count;const float* v=fmt_modtrack_collision_chunk(chunk,&count);
        const float* anchors=fmt_modtrack_collision_anchors(chunk);
        for(uint32_t i=0;i<count;i+=3) {
            float p[3][3];
            for(int j=0;j<3;j++)fmt_modtrack_scale_point(v+3*(i+j),anchors?anchors+4*(i+j):NULL,scale,p[j]);
            if(x<fminf(p[0][0],fminf(p[1][0],p[2][0]))||x>fmaxf(p[0][0],fmaxf(p[1][0],p[2][0]))||z<fminf(p[0][2],fminf(p[1][2],p[2][2]))||z>fmaxf(p[0][2],fmaxf(p[1][2],p[2][2])))continue;
            float ax=p[1][0]-p[0][0],az=p[1][2]-p[0][2],bx=p[2][0]-p[0][0],bz=p[2][2]-p[0][2],den=ax*bz-az*bx;
            if(fabsf(den)<.0001f)continue;
            float u=((x-p[0][0])*bz-(z-p[0][2])*bx)/den,w=(ax*(z-p[0][2])-az*(x-p[0][0]))/den;
            if(u<0||w<0||u+w>1)continue;
            float y=p[0][1]+u*(p[1][1]-p[0][1])+w*(p[2][1]-p[0][1]),d=fabsf(y-source_y);
            if(d<distance){best=y;distance=d;}
        }
    }
    return best;
}
