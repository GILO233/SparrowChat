// SendInput targets the foreground queue. Recheck our own focused edit before every pair.
#define NOMINMAX
#include <windows.h>
#include <msctf.h>

#include <wrl/client.h>
#include <algorithm>
#include <string>
#include <vector>
using Microsoft::WRL::ComPtr;
using namespace std;
#define API extern "C" __declspec(dllexport)
static bool focused(HWND w){
    return w && GetFocus()==w && GetForegroundWindow()==GetAncestor(w,GA_ROOT) &&
           GetWindowThreadProcessId(w,nullptr)==GetCurrentThreadId();
}
static int profile(wchar_t *out,int cap){
    HKL hkl=GetKeyboardLayout(0);
    LANGID lang=LOWORD((ULONG_PTR)hkl);
    ComPtr<ITfInputProcessorProfileMgr> mgr;
    TF_INPUTPROCESSORPROFILE p{};
    if(SUCCEEDED(CoCreateInstance(CLSID_TF_InputProcessorProfiles,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&mgr))) &&
       mgr->GetActiveProfile(GUID_TFCAT_TIP_KEYBOARD,&p)==S_OK && p.dwProfileType==TF_PROFILETYPE_INPUTPROCESSOR){
        lang=p.langid;
        ComPtr<ITfInputProcessorProfiles> names;
        BSTR name=nullptr;
        if(SUCCEEDED(mgr.As(&names)) && SUCCEEDED(names->GetLanguageProfileDescription(p.clsid,p.langid,p.guidProfile,&name)) && name)
            wcsncpy_s(out,cap,name,_TRUNCATE);
        SysFreeString(name);
    }
    if(!*out)return 0;
    return PRIMARYLANGID(lang)==LANG_CHINESE?1:0;
}
API int ImeProfile(wchar_t* out,int cap){
    if(!out || cap<2)return -1;
    *out=0;
    return profile(out,cap);
}
struct Session final:ITfUIElementSink {
    LONG refs=1;
    HWND window;
    ComPtr<ITfThreadMgr> tm;
    ComPtr<ITfUIElementMgr> ui;
    ComPtr<ITfSource> source;
    TfClientId client=TF_CLIENTID_NULL;
    DWORD cookie=TF_INVALID_COOKIE;
    bool activated=false,active=false;
    wstring candidates;
    DWORD candidateId=TF_INVALID_UIELEMENTID;
    explicit Session(HWND w):window(w){}
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id,void** obj) override {
        if(!obj)return E_POINTER;
        *obj=nullptr;
        if(id!=IID_IUnknown && id!=__uuidof(ITfUIElementSink))return E_NOINTERFACE;
        *obj=static_cast<ITfUIElementSink*>(this);AddRef();return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override{return InterlockedIncrement(&refs);}
    ULONG STDMETHODCALLTYPE Release() override{
        auto n=InterlockedDecrement(&refs);if(!n)delete this;return n;
    }
    bool read(DWORD id){
        if(!active || !focused(window) || !ui)return false;
        ComPtr<ITfUIElement> element;
        ComPtr<ITfCandidateListUIElement> list;
        if(FAILED(ui->GetUIElement(id,&element)) || !element || FAILED(element.As(&list)))return false;
        ComPtr<ITfDocumentMgr> doc,current;
        if(SUCCEEDED(list->GetDocumentMgr(&doc)) && doc && SUCCEEDED(tm->GetFocus(&current)) &&
           current && current.Get()!=doc.Get())return false;
        UINT count=0;
        if(FAILED(list->GetCount(&count)))return false;
        wstring result;
        for(UINT i=0;i<min(count,80u);++i){
            BSTR word=nullptr;
            if(SUCCEEDED(list->GetString(i,&word)) && word && SysStringLen(word)<=128){
                result.append(word,SysStringLen(word));result+=L'\t';
            }
            SysFreeString(word);
        }
        candidateId=id;
        candidates.swap(result);return true;
    }
    HRESULT STDMETHODCALLTYPE BeginUIElement(DWORD id,BOOL* show) override{
        if(show)*show=TRUE;
        try{if(read(id) && show)*show=FALSE;}catch(...){return E_FAIL;}
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE UpdateUIElement(DWORD id) override{
        try{read(id);}catch(...){return E_FAIL;}
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE EndUIElement(DWORD id) override{
        if(candidateId==id){candidateId=TF_INVALID_UIELEMENTID;candidates.clear();}
        return S_OK;
    }
    void connect(){
        // Prefer the manager already servicing the WinForms edit control.
        auto module=GetModuleHandleW(L"msctf.dll");
        auto get=module?reinterpret_cast<decltype(&TF_GetThreadMgr)>(GetProcAddress(module,"TF_GetThreadMgr")):nullptr;
        if(get)get(tm.GetAddressOf());
        if(!tm && FAILED(CoCreateInstance(CLSID_TF_ThreadMgr,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&tm))))return;
        activated=SUCCEEDED(tm->Activate(&client));
        if(!activated)return;
        if(SUCCEEDED(tm.As(&ui)) && SUCCEEDED(ui.As(&source)))
            source->AdviseSink(__uuidof(ITfUIElementSink),static_cast<ITfUIElementSink*>(this),&cookie);
    }
    void stop(){
        active=false;
        candidates.clear();
    }
    void close(){
        stop();
        if(source && cookie!=TF_INVALID_COOKIE)source->UnadviseSink(cookie);
        if(activated)tm->Deactivate();
        ui.Reset();source.Reset();tm.Reset();
    }
};
API Session* ImeBegin(HWND w){
    if(!focused(w))return nullptr;
    auto s=new(nothrow) Session(w);
    if(s){
        s->connect();
        if(!s->activated || s->cookie==TF_INVALID_COOKIE){s->close();s->Release();return nullptr;}
    }
    return s;
}
API void ImeEnd(Session* s){
    if(!s)return;
    s->close();s->Release();
}
static int preedit(Session*,wchar_t*,int);
static int sendKey(Session* s,int key,bool selecting){
    if(!s || !focused(s->window))return -1;
    if(!selecting && (key<'A' || key>'Z') && key!=VK_OEM_7 && key!=VK_BACK && key!=VK_NEXT && key!=VK_PRIOR && key!=VK_ESCAPE)return 0;
    for(int v:{VK_CONTROL,VK_SHIFT,VK_LWIN,VK_RWIN,VK_MENU})
        if(GetAsyncKeyState(v)&0x8000)return -2;
    if(selecting || key==VK_BACK || key==VK_NEXT || key==VK_PRIOR || key==VK_ESCAPE){
        wchar_t value[512]={};
        if(preedit(s,value,512)<=0)return -3;
    }
    INPUT events[2]={};
    for(auto& e:events){e.type=INPUT_KEYBOARD;e.ki.wVk=static_cast<WORD>(key);}
    if(key==VK_NEXT || key==VK_PRIOR)events[0].ki.dwFlags=events[1].ki.dwFlags=KEYEVENTF_EXTENDEDKEY;
    events[1].ki.dwFlags|=KEYEVENTF_KEYUP;
    s->active=true;s->candidates.clear();
    if(!focused(s->window))return -1;
    UINT sent=SendInput(2,events,sizeof(INPUT));
    if(sent==1)SendInput(1,events+1,sizeof(INPUT));
    if(sent!=2)return 0;
    return 1;
}
API int ImeSend(Session* s,int key){return sendKey(s,key,false);}
API int ImeCandidates(Session* s,wchar_t* out,int cap){
    if(!s || !focused(s->window) || !out || cap<2)return -1;
    if(s->candidates.empty())return 0;
    wcsncpy_s(out,cap,s->candidates.c_str(),_TRUNCATE);
    return 1;
}
// This dedicated edit control is owned by this STA and contains only our spelling.
API HRESULT ImeTerminate(Session* s){
    if(!s || !s->tm || !focused(s->window))return E_ACCESSDENIED;
    ComPtr<ITfDocumentMgr> doc;
    ComPtr<ITfContext> ctx;
    ComPtr<ITfContextOwnerCompositionServices> owner;
    if(FAILED(s->tm->GetFocus(&doc)) || !doc || FAILED(doc->GetTop(&ctx)) || !ctx)return E_FAIL;
    HRESULT hr=ctx.As(&owner);
    if(FAILED(hr) || !owner)return E_NOINTERFACE;
    if(!focused(s->window))return E_ACCESSDENIED;
    return owner->TerminateComposition(nullptr);
}

// A synchronous, read-only TSF edit session. Never read surrounding or committed text.
struct PreeditReader final : ITfEditSession {
    LONG refs=1;
    ComPtr<ITfContext> context;
    wchar_t text[512]={};
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id,void** out) override {
        if(!out)return E_POINTER;
        *out=nullptr;
        if(id!=IID_IUnknown && id!=__uuidof(ITfEditSession))return E_NOINTERFACE;
        *out=static_cast<ITfEditSession*>(this);AddRef();return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override{return InterlockedIncrement(&refs);}
    ULONG STDMETHODCALLTYPE Release() override{
        auto n=InterlockedDecrement(&refs);if(!n)delete this;return n;
    }
    HRESULT STDMETHODCALLTYPE DoEditSession(TfEditCookie cookie) override {
        ComPtr<ITfContextComposition> composition;
        ComPtr<IEnumITfCompositionView> views;
        ComPtr<ITfCompositionView> view;
        ComPtr<ITfRange> range;
        ULONG fetched=0;
        if(FAILED(context.As(&composition)) || FAILED(composition->EnumCompositions(&views)) || !views ||
           views->Next(1,&view,&fetched)!=S_OK || !view || FAILED(view->GetRange(&range)) || !range)return S_FALSE;
        ULONG length=0;
        if(FAILED(range->GetText(cookie,0,text,511,&length)) || !length || length>=511)return S_FALSE;
        text[length]=0;return S_OK;
    }
};
static int preedit(Session* s,wchar_t* out,int cap){
    if(s->activated && s->tm){
        ComPtr<ITfDocumentMgr> doc;
        ComPtr<PreeditReader> read;
        read.Attach(new(nothrow) PreeditReader());
        HRESULT result=E_FAIL;
        if(read && SUCCEEDED(s->tm->GetFocus(&doc)) && doc &&
           SUCCEEDED(doc->GetTop(&read->context)) && read->context &&
           read->context->RequestEditSession(s->client,read.Get(),TF_ES_SYNC|TF_ES_READ,&result)==S_OK &&
           result==S_OK && wcslen(read->text)<static_cast<size_t>(cap)){
            wcscpy_s(out,cap,read->text);
            return 1;
        }
    }
    return 0;
}
// Never infer the preedit from committed text or from the top candidate.
API int ImePreedit(Session* s,wchar_t* out,int cap){
    if(!s || !focused(s->window) || !out || cap<2)return -1;
    return preedit(s,out,cap);
}
// Look up the actual displayed text, never the VR wheel index (filtered/reordered).
API int ImeChoose(Session* s,const wchar_t* word){
    if(!s || !s->active || !s->ui || !word || !*word || !focused(s->window) ||
       s->candidateId==TF_INVALID_UIELEMENTID || s->candidates.empty())return 0;
    const auto id=s->candidateId;
    ComPtr<ITfUIElement> element;
    ComPtr<ITfCandidateListUIElement> list;
    if(FAILED(s->ui->GetUIElement(id,&element)) || !element || FAILED(element.As(&list)))return 0;
    ComPtr<ITfDocumentMgr> doc,current;
    if(FAILED(s->tm->GetFocus(&current)) || !current)return 0;
    if(SUCCEEDED(list->GetDocumentMgr(&doc)) && doc && current.Get()!=doc.Get())return 0;
    // Only this tested Xunfei profile uses page-local number keys. Keep the
    // unfiltered native slot, including entries excluded from the VR wheel.
    ComPtr<ITfInputProcessorProfileMgr> mgr;
    TF_INPUTPROCESSORPROFILE p{};
    const GUID xunfei={0x0c7479af,0xf27f,0x488c,{0xa4,0x6b,0x5b,0xda,0x6b,0xf4,0x3e,0x50}};
    bool digits=SUCCEEDED(CoCreateInstance(CLSID_TF_InputProcessorProfiles,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&mgr))) &&
        mgr->GetActiveProfile(GUID_TFCAT_TIP_KEYBOARD,&p)==S_OK && IsEqualGUID(p.guidProfile,xunfei);
    ComPtr<ITfCandidateListUIElementBehavior> behavior;
    UINT count=0;
    if(FAILED(list->GetCount(&count)))return 0;
    for(UINT i=0;i<min(count,80u);++i){
        BSTR value=nullptr;
        bool match=SUCCEEDED(list->GetString(i,&value)) && value && wcscmp(word,value)==0;
        SysFreeString(value);
        if(!match)continue;
        if(!focused(s->window) || s->candidateId!=id)return 0;
        if(digits && i<9)return sendKey(s,'1'+i,true)==1?2:0;
        if(FAILED(list.As(&behavior)) || behavior->SetSelection(i)!=S_OK)return 0;
        UINT selected=0;
        if(!focused(s->window) || s->candidateId!=id || list->GetSelection(&selected)!=S_OK || selected!=i)return 0;
        // Cloud candidates can be reordered even during the selection callback.
        value=nullptr;
        match=SUCCEEDED(list->GetString(selected,&value)) && value && wcscmp(word,value)==0;
        SysFreeString(value);
        if(!match || !focused(s->window) || s->candidateId!=id)return 0;
        return behavior->Finalize()==S_OK?1:0;
    }
    return 0;
}
