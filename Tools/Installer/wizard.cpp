#include <windows.h>
#include <msi.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <string>
#include "version.h"
using namespace std;
constexpr auto title=L"雀语输入法 · SparrowChat";
wstring folder;
bool done=false,busy=false,installed=false,upgrade=false,testing=false;
bool runtime(){
    DWORD n=0,size=sizeof n;
    return RegGetValueW(HKEY_LOCAL_MACHINE,L"SOFTWARE\\Microsoft\\NET Framework Setup\\NDP\\v4\\Full",
        L"Release",RRF_RT_REG_DWORD,nullptr,&n,&size)==ERROR_SUCCESS && n>=528040;
}
bool valid(const wstring &p){
    return p.size()>3 && p.size()<195 && iswalpha(p[0]) && p[1]==':' && p[2]=='\\' &&
        p.find_first_of(L"\"<>|?*/:\r\n\t[]",2)==wstring::npos &&
        p.back()!=L'.' && p.back()!=L' ' && !PathIsRootW(p.c_str()) &&
        p.find(L"\\..\\")==wstring::npos && p.find(L"\\.\\")==wstring::npos;
}
void browse(HWND h){
    IFileOpenDialog* dlg=nullptr;
    if(FAILED(CoCreateInstance(CLSID_FileOpenDialog,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&dlg))))return;
    dlg->SetOptions(FOS_PICKFOLDERS|FOS_FORCEFILESYSTEM|FOS_PATHMUSTEXIST);
    dlg->SetTitle(L"选择位置，将在此处创建 SparrowChat 文件夹");
    IShellItem* item=nullptr;
    if(SUCCEEDED(dlg->Show(h)) && SUCCEEDED(dlg->GetResult(&item))){
        PWSTR path=nullptr;
        if(SUCCEEDED(item->GetDisplayName(SIGDN_FILESYSPATH,&path))){
            wstring dir=path;
            if(_wcsicmp(PathFindFileNameW(path),L"SparrowChat"))dir+=(dir.back()==L'\\'?L"":L"\\")+wstring(L"SparrowChat");
            SetDlgItemTextW(h,204,dir.c_str());
            CoTaskMemFree(path);
        }
        item->Release();
    }
    dlg->Release();
}
UINT package(HWND h,bool verify){
    HRSRC res=FindResourceW(nullptr,MAKEINTRESOURCE(102),RT_RCDATA);
    if(!res)return ERROR_RESOURCE_DATA_NOT_FOUND;
    auto data=LockResource(LoadResource(nullptr,res));
    DWORD len=SizeofResource(nullptr,res),count=0;
    wchar_t base[MAX_PATH],key[48]; GUID id;
    DWORD size=GetTempPathW(MAX_PATH,base);
    if(!data || !size || size>=MAX_PATH-55 || FAILED(CoCreateGuid(&id)) || !StringFromGUID2(id,key,48))return ERROR_BAD_PATHNAME;
    wstring dir=wstring(base)+key,path=dir+L"\\SparrowChat.msi";
    if(!CreateDirectoryW(dir.c_str(),nullptr))return GetLastError();
    HANDLE f=CreateFileW(path.c_str(),GENERIC_WRITE,0,nullptr,CREATE_NEW,FILE_ATTRIBUTE_NORMAL,nullptr);
    UINT code=ERROR_WRITE_FAULT;
    if(f!=INVALID_HANDLE_VALUE){
        bool ok=WriteFile(f,data,len,&count,nullptr) && count==len;
        CloseHandle(f);
        if(ok){
            code=MsiVerifyPackageW(path.c_str());
            if(!code && !verify){
                HWND owner=h;
                MsiSetInternalUI(INSTALLUILEVEL_BASIC,&owner);
                wstring props=L"REBOOT=ReallySuppress APPDIR=\""+folder+L"\" DESKTOPLINK="+
                    (IsDlgButtonChecked(h,206)==BST_CHECKED?L"1":L"0");
                code=MsiInstallProductW(path.c_str(),props.c_str());
            }
        }
        DeleteFileW(path.c_str());
    }
    RemoveDirectoryW(dir.c_str());
    return code;
}
void finish(HWND h){
    done=true;
    SetDlgItemTextW(h,201,installed?L"此版本已经安装":L"安装完成");
    SetDlgItemTextW(h,202,L"从开始菜单或任务栏托盘打开雀语输入法。");
    SendDlgItemMessageW(h,204,EM_SETREADONLY,TRUE,0);
    SetDlgItemTextW(h,205,L"打开");
    SetDlgItemTextW(h,206,L"立即启动 SparrowChat");
    CheckDlgButton(h,206,BST_UNCHECKED);
    SetDlgItemTextW(h,207,L"首次使用请启动 SteamVR，并为「显示或隐藏键盘」绑定手柄按键。");
    ShowWindow(GetDlgItem(h,IDCANCEL),SW_HIDE);
    SetDlgItemTextW(h,IDOK,L"完成");
    SetFocus(GetDlgItem(h,IDOK));
}
INT_PTR CALLBACK wizard(HWND h,UINT msg,WPARAM w,LPARAM){
    if(msg==WM_INITDIALOG){
        SendMessageW(h,WM_SETICON,ICON_BIG,(LPARAM)LoadIconW(GetModuleHandleW(nullptr),MAKEINTRESOURCE(101)));
        wchar_t local[MAX_PATH]={},old[40]={},location[MAX_PATH]={};
        SHGetFolderPathW(nullptr,CSIDL_LOCAL_APPDATA,nullptr,0,local);
        folder=wstring(local)+L"\\Programs\\SparrowChat";
        installed=MsiQueryProductStateW(PRODUCT)==INSTALLSTATE_DEFAULT;
        upgrade=MsiEnumRelatedProductsW(UPGRADE,0,0,old)==ERROR_SUCCESS;
        DWORD size=sizeof location;
        if((installed || upgrade) && !RegGetValueW(HKEY_CURRENT_USER,L"Software\\SparrowChat\\Files",L"Location",RRF_RT_REG_SZ,nullptr,location,&size))folder=location;
        PathRemoveBackslashW(folder.data()); folder.resize(wcslen(folder.c_str()));
        SetDlgItemTextW(h,204,folder.c_str());
        SetDlgItemTextW(h,201,(wstring(upgrade?L"更新雀语输入法  ·  ":L"安装雀语输入法  ·  ")+VERSION).c_str());
        if(upgrade){
            SetDlgItemTextW(h,IDOK,L"更新");
            SetDlgItemTextW(h,207,L"请先退出雀语和 SteamVR。建议保留原目录，以免原有的 SteamVR 启动路径失效。");
        }
        if(installed)finish(h);
        return TRUE;
    }
    if(busy)return msg==WM_CLOSE || msg==WM_COMMAND;
    if(msg==WM_CLOSE || (msg==WM_COMMAND && LOWORD(w)==IDCANCEL)){if(testing)DestroyWindow(h);else EndDialog(h,0);return TRUE;}
    if(msg!=WM_COMMAND)return FALSE;
    if(LOWORD(w)==205){
        if(done)ShellExecuteW(h,L"open",folder.c_str(),nullptr,nullptr,SW_SHOW);
        else browse(h);
        return TRUE;
    }
    if(LOWORD(w)!=IDOK)return FALSE;
    if(done){
        if(IsDlgButtonChecked(h,206)==BST_CHECKED &&
           (INT_PTR)ShellExecuteW(h,L"open",(folder+L"\\SparrowChat.exe").c_str(),nullptr,folder.c_str(),SW_SHOW)<=32){
            MessageBoxW(h,L"未能启动，请检查安装目录。",title,MB_ICONERROR);return TRUE;
        }
        EndDialog(h,0);return TRUE;
    }
    wchar_t path[512]={};
    GetDlgItemTextW(h,204,path,512);
    PathRemoveBackslashW(path);
    if(!valid(path)){
        MessageBoxW(h,L"请指定本机磁盘上的有效子目录，路径长度不超过 194 个字符。",title,MB_ICONWARNING);return TRUE;
    }
    folder=path;
    if(PathFileExistsW(path) && !PathIsDirectoryEmptyW(path) &&
        (!upgrade || !PathFileExistsW((folder+L"\\SparrowChat.exe").c_str()) ||
        !PathFileExistsW((folder+L"\\FirstRun.txt").c_str()))){
        MessageBoxW(h,L"目录已有其他文件，请选择空目录或原来的安装目录。",title,MB_ICONWARNING);return TRUE;
    }
    busy=true;
    SetDlgItemTextW(h,IDOK,L"请稍候");
    UINT code=package(h,false);
    busy=false;
    if(code==ERROR_SUCCESS || code==ERROR_SUCCESS_REBOOT_REQUIRED)finish(h);
    else{
        SetDlgItemTextW(h,IDOK,L"重试");
        if(code!=ERROR_INSTALL_USEREXIT)
            MessageBoxW(h,(L"安装未完成，Windows Installer 错误码 "+to_wstring(code)+L"。\n请退出正在运行的雀语输入法，并确认目录可写。").c_str(),title,MB_ICONERROR);
    }
    return TRUE;
}
int WINAPI wWinMain(HINSTANCE app,HINSTANCE,PWSTR args,int){
    SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32);
    if(!wcscmp(args,L"/verify")){
        if(!FindResourceW(app,MAKEINTRESOURCE(103),RT_DIALOG) || !valid(L"D:\\测试\\雀语") || valid(L"D:\\") || valid(L"C:\\inject\""))return 1;
        return package(nullptr,true);
    }
    if(!wcscmp(args,L"/check-dialog")){
        OleInitialize(nullptr);
        testing=true;
        HWND h=CreateDialogW(app,MAKEINTRESOURCE(103),nullptr,wizard);
        bool ok=h && GetDlgItem(h,205) && GetDlgItem(h,206) && valid(folder) && runtime();
        if(h){SendMessageW(h,WM_CLOSE,0,0);ok=ok && !IsWindow(h);}
        OleUninitialize();
        return ok?0:2;
    }
    if(!runtime()){
        if(MessageBoxW(nullptr,L"雀语需要 .NET Framework 4.8 或更高版本。\n是否打开微软官方下载页？安装运行时后，请重新打开本安装程序。",title,MB_YESNO|MB_ICONINFORMATION)==IDYES)
            ShellExecuteW(nullptr,L"open",L"https://dotnet.microsoft.com/zh-cn/download/dotnet-framework/net48",nullptr,nullptr,SW_SHOW);
        return 1;
    }
    OleInitialize(nullptr);
    auto result=DialogBoxW(app,MAKEINTRESOURCE(103),nullptr,wizard);
    OleUninitialize();
    return (int)result;
}
