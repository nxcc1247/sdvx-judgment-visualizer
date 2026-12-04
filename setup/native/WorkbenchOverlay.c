// Native SDVX workbench display. The official SDK brackets and restores the D3D9 scene.
#define COBJMACROS
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <d3d9.h>
#include "spicesdk.h"
#include <stdio.h>
#include <string.h>

enum { MAX_PIXELS=3840*2160, HEADER=128, MAGIC=0x31535756 };
typedef struct {
    LONG magic, open, lease, producer, target_w, target_h, sequence, width, height;
    LONG mouse_x, mouse_y, click, click_x, click_y, device_ready, presented, renderer_error, generation, frame_generation, raw_mouse_generation;
    LONG mouse_held,wheel,editing,key_serial,character,key_ack,fullscreen_key,frames_presented,request_frame;
} Header;
static HANDLE mapping, request, stop, registrar, pixels, display_tick;
static Header *shared;
static spice_sdk_register_d3d9_func *register_draw;
static IDirect3DTexture9 *texture;
static int tex_w, tex_h, last_sequence, was_down, was_open, generation;
typedef struct {float x,y,z,rhw; DWORD color; float u,v;} Vertex;
#define FVF (D3DFVF_XYZRHW | D3DFVF_DIFFUSE | D3DFVF_TEX1)

static void drop_texture(void) {
    if(texture) IDirect3DTexture9_Release(texture);
    texture=NULL; tex_w=tex_h=last_sequence=0;
}
static int copy_frame(IDirect3DDevice9 *dev) {
    int seq=InterlockedCompareExchange(&shared->sequence,0,0);
    if(!seq || (seq&1) || seq==last_sequence)return texture && last_sequence;
    if(shared->frame_generation!=shared->generation)return 0;
    int w=shared->width,h=shared->height;
    if(w<=0 || h<=0 || w>8192 || h>8192 || w*h>MAX_PIXELS)return 0;
    if(w!=tex_w || h!=tex_h){
        drop_texture();
        if(FAILED(IDirect3DDevice9_CreateTexture(dev,w,h,1,D3DUSAGE_DYNAMIC,D3DFMT_X8R8G8B8,D3DPOOL_DEFAULT,&texture,NULL)))return 0;
        tex_w=w;tex_h=h;
    }
    D3DLOCKED_RECT lock;
    if(FAILED(IDirect3DTexture9_LockRect(texture,0,&lock,NULL,D3DLOCK_DISCARD)))return 0;
    const BYTE *src=(const BYTE*)shared+HEADER;
    for(int y=0;y<h;y++)memcpy((BYTE*)lock.pBits+y*lock.Pitch,src+y*w*4,w*4);
    IDirect3DTexture9_UnlockRect(texture,0);
    if(InterlockedCompareExchange(&shared->sequence,0,0)!=seq){last_sequence=0;return 0;}
    last_sequence=seq;return 1;
}
// Never wait on the workbench during a game frame. Keep the last complete texture.
static int upload(IDirect3DDevice9 *dev) {
    int seq=InterlockedCompareExchange(&shared->sequence,0,0);
    if(!seq || (seq&1) || seq==last_sequence)return texture && last_sequence;
    DWORD acquired=WaitForSingleObject(pixels,0);
    if(acquired!=WAIT_OBJECT_0 && acquired!=WAIT_ABANDONED)return texture && last_sequence;
    int ready=copy_frame(dev);
    ReleaseMutex(pixels);
    return ready;
}
static void __cdecl render(SPICE_SDK_D3D9_EVENT event,const SPICE_SDK_D3D9_FRAME *f,void *unused) {
    (void)unused;
    if(event!=SPICE_SDK_D3D9_DRAW){
        if(event!=SPICE_SDK_D3D9_READY){drop_texture();was_open=0;}
        return;
    }
    if(!shared || !f || !f->device || !f->width || !f->height)return;
    if(!InterlockedCompareExchange(&shared->open,0,0)){
        if(was_open){drop_texture();was_open=0;}return;
    }
    if(generation!=shared->generation){drop_texture();was_open=0;generation=shared->generation;}
    HWND hwnd=(HWND)f->window;
    DWORD owner=0;
    GetWindowThreadProcessId(GetForegroundWindow(),&owner);
    if(owner!=GetCurrentProcessId() || GetTickCount()-(DWORD)shared->lease>4000){
        InterlockedExchange(&shared->open,0);drop_texture();was_open=0;return;
    }
    if(display_tick && shared->request_frame)SetEvent(display_tick);
    shared->target_w=(LONG)f->width;shared->target_h=(LONG)f->height;
    RECT r;POINT p;int mouse=GetCursorPos(&p) && ScreenToClient(hwnd,&p) && GetClientRect(hwnd,&r) && r.right>0 && r.bottom>0;
    if(mouse){shared->mouse_x=MulDiv(p.x,10000,r.right);shared->mouse_y=MulDiv(p.y,10000,r.bottom);}
    int down=0;
    if(shared->raw_mouse_generation!=generation)down=GetAsyncKeyState(GetSystemMetrics(SM_SWAPBUTTON)?VK_RBUTTON:VK_LBUTTON);
    if(mouse && was_open && (down&0x8001) && !was_down){
        shared->click_x=shared->mouse_x;shared->click_y=shared->mouse_y;InterlockedIncrement(&shared->click);
    }
    was_down=(down&0x8000)!=0;was_open=1;
    IDirect3DDevice9 *dev=(IDirect3DDevice9*)f->device;
    if(!upload(dev))return;
    float w=(float)f->width-.5f,h=(float)f->height-.5f;
    Vertex quad[]={{-.5f,-.5f,0,1,0xffffffff,0,0},{w,-.5f,0,1,0xffffffff,1,0},{-.5f,h,0,1,0xffffffff,0,1},{w,h,0,1,0xffffffff,1,1}};
    IDirect3DDevice9_SetPixelShader(dev,NULL);IDirect3DDevice9_SetVertexShader(dev,NULL);IDirect3DDevice9_SetFVF(dev,FVF);
    IDirect3DDevice9_SetRenderState(dev,D3DRS_ZENABLE,FALSE);IDirect3DDevice9_SetRenderState(dev,D3DRS_STENCILENABLE,FALSE);
    IDirect3DDevice9_SetRenderState(dev,D3DRS_ALPHATESTENABLE,FALSE);IDirect3DDevice9_SetRenderState(dev,D3DRS_ALPHABLENDENABLE,FALSE);
    IDirect3DDevice9_SetRenderState(dev,D3DRS_SRGBWRITEENABLE,FALSE);IDirect3DDevice9_SetRenderState(dev,D3DRS_LIGHTING,FALSE);
    IDirect3DDevice9_SetRenderState(dev,D3DRS_FOGENABLE,FALSE);IDirect3DDevice9_SetRenderState(dev,D3DRS_SCISSORTESTENABLE,FALSE);
    IDirect3DDevice9_SetRenderState(dev,D3DRS_CULLMODE,D3DCULL_NONE);IDirect3DDevice9_SetRenderState(dev,D3DRS_FILLMODE,D3DFILL_SOLID);
    IDirect3DDevice9_SetRenderState(dev,D3DRS_COLORWRITEENABLE,15);IDirect3DDevice9_SetRenderState(dev,D3DRS_CLIPPLANEENABLE,0);
    IDirect3DDevice9_SetTexture(dev,0,(IDirect3DBaseTexture9*)texture);
    IDirect3DDevice9_SetTextureStageState(dev,0,D3DTSS_COLOROP,D3DTOP_SELECTARG1);IDirect3DDevice9_SetTextureStageState(dev,0,D3DTSS_COLORARG1,D3DTA_TEXTURE);
    IDirect3DDevice9_SetTextureStageState(dev,0,D3DTSS_TEXCOORDINDEX,0);IDirect3DDevice9_SetTextureStageState(dev,0,D3DTSS_TEXTURETRANSFORMFLAGS,D3DTTFF_DISABLE);
    IDirect3DDevice9_SetTextureStageState(dev,0,D3DTSS_ALPHAOP,D3DTOP_DISABLE);IDirect3DDevice9_SetTextureStageState(dev,1,D3DTSS_COLOROP,D3DTOP_DISABLE);
    IDirect3DDevice9_SetSamplerState(dev,0,D3DSAMP_MINFILTER,D3DTEXF_LINEAR);IDirect3DDevice9_SetSamplerState(dev,0,D3DSAMP_MAGFILTER,D3DTEXF_LINEAR);
    IDirect3DDevice9_SetSamplerState(dev,0,D3DSAMP_SRGBTEXTURE,FALSE);IDirect3DDevice9_SetSamplerState(dev,0,D3DSAMP_ADDRESSU,D3DTADDRESS_CLAMP);IDirect3DDevice9_SetSamplerState(dev,0,D3DSAMP_ADDRESSV,D3DTADDRESS_CLAMP);
    if(SUCCEEDED(IDirect3DDevice9_DrawPrimitiveUP(dev,D3DPT_TRIANGLESTRIP,2,quad,sizeof(Vertex))) && shared->presented!=last_sequence){
        InterlockedExchange(&shared->presented,last_sequence);InterlockedIncrement(&shared->frames_presented);
    }
    if(mouse){
        float x=(float)p.x*f->width/r.right,y=(float)p.y*f->height/r.bottom,s=(float)f->height/90+5;
        Vertex cursor[]={{x,y,0,1,0xffffffff,0,0},{x+2,y+s,0,1,0xffffffff,0,0},{x+s*.65f,y+s*.7f,0,1,0xff00f2db,0,0}};
        IDirect3DDevice9_SetTextureStageState(dev,0,D3DTSS_COLORARG1,D3DTA_DIFFUSE);
        IDirect3DDevice9_DrawPrimitiveUP(dev,D3DPT_TRIANGLELIST,1,cursor,sizeof(Vertex));
    }
}
static DWORD WINAPI register_on_open(void *unused){
    (void)unused;
    HANDLE events[]={stop,request};
    if(WaitForMultipleObjects(2,events,FALSE,INFINITE)==WAIT_OBJECT_0+1){
        int result=register_draw(render,NULL);
        InterlockedExchange(&shared->device_ready,result==SPICE_SDK_STATUS_SUCCESS?1:-1);
    }
    return 0;
}
static void __cdecl cleanup(void){
    if(stop)SetEvent(stop);
    if(registrar){WaitForSingleObject(registrar,INFINITE);CloseHandle(registrar);}
    drop_texture();
    if(shared){InterlockedExchange(&shared->magic,0);UnmapViewOfFile(shared);shared=NULL;}
    if(mapping)CloseHandle(mapping);
    if(display_tick)CloseHandle(display_tick);
    if(pixels)CloseHandle(pixels);
    if(request)CloseHandle(request);
    if(stop)CloseHandle(stop);
}
SPICE_SDK_ENTRY_POINT spice_sdk_entry_point(spice_sdk_init_func *init){
    SPICE_SDK_V0 sdk={0};sdk.size=sizeof(sdk);
    if(!init || init(0,cleanup,&sdk)!=SPICE_SDK_STATUS_SUCCESS || !sdk.register_d3d9)return 0;
    register_draw=sdk.register_d3d9;
    wchar_t name[96];
    swprintf(name,96,L"Local\\VoltexStudio.NativeDesk.1.%lu",(unsigned long)GetCurrentProcessId());
    mapping=CreateFileMappingW(INVALID_HANDLE_VALUE,NULL,PAGE_READWRITE,0,HEADER+4*MAX_PIXELS,name);
    if(!mapping || GetLastError()==ERROR_ALREADY_EXISTS)return 0;
    shared=MapViewOfFile(mapping,FILE_MAP_WRITE,0,0,0);
    if(!shared)return 0;
    size_t base=wcslen(name);
    wcscat(name,L".frame");display_tick=CreateEventW(NULL,FALSE,FALSE,name);
    name[base]=0;wcscat(name,L".pixels");pixels=CreateMutexW(NULL,FALSE,name);
    name[base]=0;wcscat(name,L".open");request=CreateEventW(NULL,FALSE,FALSE,name);stop=CreateEventW(NULL,TRUE,FALSE,NULL);
    if(pixels && request && stop)registrar=CreateThread(NULL,0,register_on_open,NULL,0,NULL);
    if(!registrar)return 0;
    InterlockedExchange(&shared->magic,MAGIC);
    return 1;
}
