"""Build a per-user Windows Installer package with an embedded cabinet. No third-party build tools."""
import ctypes as c
import hashlib, os, struct, subprocess, uuid
from pathlib import Path

repo=Path(__file__).resolve().parents[2]
src=repo/"BuildRelease"
out=repo/"obj"/"Installer"
out.mkdir(parents=True,exist_ok=True)
version="0.60.12"
target=out/"setup.msi"
target.parent.mkdir(exist_ok=True)
os.chdir(out)
api=c.WinDLL("msi")
D=c.c_uint
def check(err):
    if err: raise OSError(err,"Windows Installer")
def guid(name):
    return "{"+str(uuid.uuid5(uuid.NAMESPACE_URL,"sparrowchat.local/"+name)).upper()+"}"
def table(name,columns,keys,rows):
    defs=[v.split(":") for v in columns.split()]
    lines=[[x[0] for x in defs],[x[1] for x in defs],[name,*keys.split()]]
    for row in rows:
        assert len(row)==len(defs),row
        lines.append(row)
    Path(name+".idt").write_bytes("".join("\t".join(map(str,row))+"\r\n" for row in lines).encode("ascii"))
    err=api.MsiDatabaseImportW(db,str(out),name+".idt")
    if err:raise RuntimeError((name,err))
def stream(name,path):
    view=D()
    check(api.MsiDatabaseOpenViewW(db,"INSERT INTO "+chr(96)+"_Streams"+chr(96)+" ("+chr(96)+"Name"+chr(96)+", "+chr(96)+"Data"+chr(96)+") VALUES (?, ?)",c.byref(view)))
    record=api.MsiCreateRecord(2)
    check(api.MsiRecordSetStringW(record,1,name))
    check(api.MsiRecordSetStreamW(record,2,str(path)))
    check(api.MsiViewExecute(view,record))
    api.MsiCloseHandle(record);api.MsiCloseHandle(view)

# Explicit allowlist: never collect a developer's settings, logs, keys, or add-on models.
folders={
"":"SparrowChat.exe SparrowGlide.dll PinyinD3D.dll SparrowOcr.dll PinyinMetrics.exe openvr_api.dll OpenVR-LICENSE.txt keyboard.vrmanifest FirstRun.txt GoogleSpeech-LICENSE.txt",
"Data":"",
"Data/Kuaizi":"GPL-3.0.txt LGPL-3.0.txt NOTICE.txt Latin.cs Slip.cs",
"Data/SteamVR":"actions.json touch.json TabIcon.png",
"Data/VRRime":"NOTICE.txt rime.dll rime-LICENSE.txt version-info.txt VRCompose.exe WindowsPinyin.exe wanxiang-LICENSE.txt",
"Data/VRRime/build":"default.yaml vrwl.schema.yaml vrwx.prism.bin vrwx.schema.yaml wanxiang.reverse.bin wanxiang.table.bin"}
dirs=[("TARGETDIR","","SourceDir"),("LocalAppDataFolder","TARGETDIR","."),("PROGRAMS","LocalAppDataFolder","Programs"),("APPDIR","PROGRAMS","SPARROW|SparrowChat"),("ProgramMenuFolder","TARGETDIR","."),("DesktopFolder","TARGETDIR",".")]
parts=[];files=[];hashes=[];reg=[];links=[];cab=[];sources={}
# Append new files to keep the existing MSI registry key paths stable.
for folder,names in [*folders.items(), ("","SparrowIme.dll")]:
    owner=folder.split("/")[-1] if folder else "APPDIR"
    if folder:dirs.append((owner,folder.split("/")[-2] if "/" in folder else "APPDIR",owner))
    for name in names.split():
        rel=(folder+"/"+name).lstrip("/")
        path=src/rel if name!="FirstRun.txt" else repo/"Tools"/"Installer"/name
        if not path.is_file() or path.is_symlink():raise FileNotFoundError(path)
        n=len(files)+1
        fid="F%03d"%n
        comp="C%03d"%n
        sources[fid]=path
        parts.append((comp,guid("component/"+rel),owner,260,"","R"+fid))
        reg.append(("R"+fid,1,r"Software\SparrowChat\Files",fid,version,comp))
        links.append(("Main",comp))
        # Stable, unique short names for cabinet members and MSI extraction.
        suffix=path.suffix[1:4].upper()
        short="SP%05d."%n+suffix
        files.append((fid,comp,short+"|"+name,path.stat().st_size,"","",512,n))
        md5=hashlib.md5(path.read_bytes()).digest()
        hashes.append((fid,0,*struct.unpack("<4i",md5)))
        cab.append('"'+os.path.relpath(path)+'" '+fid)
ddf=['.OPTION EXPLICIT','.Set CabinetNameTemplate=payload.cab','.Set DiskDirectoryTemplate=.','.Set MaxDiskSize=0','.Set MaxCabinetSize=0','.Set Cabinet=on','.Set Compress=on','.Set CompressionType=LZX','.Set CompressionMemory=21','.Set UniqueFiles=on']
Path("files.ddf").write_bytes(("\r\n".join(ddf+cab)+"\r\n").encode("ascii"))
subprocess.run(["makecab.exe","/F","files.ddf"],check=True,stdout=subprocess.DEVNULL)
parts.append(("DesktopLink",guid("desktop"),"DesktopFolder",260,'DESKTOPLINK="1"',"DesktopReg"))
reg.append(("DesktopReg",1,r"Software\SparrowChat\Files","Desktop","1","DesktopLink"))
reg.append(("InstallFolder",1,r"Software\SparrowChat\Files","Location","[APPDIR]","C001"))
links.append(("Main","DesktopLink"))
Path("version.h").write_text('#define PRODUCT L"'+guid("product/"+version)+'"\n#define UPGRADE L"'+guid("upgrade")+'"\n#define VERSION L"'+version+'"\n')
db=D()
tmp=out/"test.msi"
tmp.unlink(missing_ok=True)
check(api.MsiOpenDatabaseW(str(tmp),c.c_void_p(3),c.byref(db)))
info=D()
check(api.MsiGetSummaryInformationW(db,None,12,c.byref(info)))
for key,value in [(2,"Installation Database"),(3,"SparrowChat"),(4,"SparrowChat"),(7,"x64;1033"),(9,"{"+str(uuid.uuid4()).upper()+"}"),(14,500),(15,10),(18,"SparrowChat")]:
    check(api.MsiSummaryInfoSetPropertyW(info,key,3 if isinstance(value,int) else 30,value if isinstance(value,int) else 0,None,value if isinstance(value,str) else None))
check(api.MsiSummaryInfoPersist(info));api.MsiCloseHandle(info)
props={"ProductName":"SparrowChat","ProductVersion":version,"Manufacturer":"SparrowChat","ProductLanguage":"1033","ProductCode":guid("product/"+version),"UpgradeCode":guid("upgrade"),"INSTALLLEVEL":"1","SecureCustomProperties":"PREVIOUS;NEWER;APPDIR;DESKTOPLINK","ARPNOMODIFY":"1"}
table("Property","Property:s72 Value:l0","Property",props.items())
table("Directory","Directory:s72 Directory_Parent:S72 DefaultDir:l255","Directory",dirs)
table("Component","Component:s72 ComponentId:S38 Directory_:s72 Attributes:i2 Condition:S255 KeyPath:S72","Component",parts)
table("Registry","Registry:s72 Root:i2 Key:l255 Name:L255 Value:L0 Component_:s72","Registry",reg)
table("Feature","Feature:s38 Feature_Parent:S38 Title:L64 Description:L255 Display:I2 Level:i2 Directory_:S72 Attributes:i2","Feature",[("Main","","SparrowChat","",1,1,"APPDIR",0)])
table("FeatureComponents","Feature_:s38 Component_:s72","Feature_ Component_",links)
table("File","File:s72 Component_:s72 FileName:l255 FileSize:i4 Version:S72 Language:S20 Attributes:I2 Sequence:i2","File",files)
table("MsiFileHash","File_:s72 Options:i2 HashPart1:i4 HashPart2:i4 HashPart3:i4 HashPart4:i4","File_",hashes)
table("Media","DiskId:i2 LastSequence:i4 DiskPrompt:L64 Cabinet:S255 VolumeLabel:S32 Source:S72","DiskId",[(1,len(files),"","#payload.cab","","")])
table("Shortcut","Shortcut:s72 Directory_:s72 Name:l128 Component_:s72 Target:s72 Arguments:S255 Description:L255 Hotkey:I2 Icon_:S72 IconIndex:I2 ShowCmd:I2 WkDir:S72","Shortcut",[
 ("DesktopApp","DesktopFolder","SPARROW|SparrowChat","DesktopLink","[#F001]","","SparrowChat","","","",1,"APPDIR"),
 ("OpenApp","ProgramMenuFolder","SPARROW|SparrowChat","C001","[#F001]","","SparrowChat","","","",1,"APPDIR")])
table("Upgrade","UpgradeCode:s38 VersionMin:S20 VersionMax:S20 Language:S255 Attributes:i4 Remove:S255 ActionProperty:s72","UpgradeCode VersionMin VersionMax Language Attributes",[(guid("upgrade"),"0.0.0",version,"",256,"","PREVIOUS"),(guid("upgrade"),version,"","",2,"","NEWER")])
table("LaunchCondition","Condition:s255 Description:l255","Condition",[("Installed OR (VersionNT64 AND NOT NEWER)","Requires 64-bit Windows. Uninstall a newer version before downgrading.")])
# Recover the actual per-user install directory before MSI resolves file paths.
# AppSearch queries these tables even for a registry-only search. Keep them
# empty: SavedFolder is a raw registry value, not a file signature.
table("Signature","Signature:s72 FileName:s255 MinVersion:S20 MaxVersion:S20 MinSize:I4 MaxSize:I4 MinDate:I4 MaxDate:I4 Languages:S255","Signature",[])
table("CompLocator","Signature_:s72 ComponentId:s38 Type:I2","Signature_",[])
table("IniLocator","Signature_:s72 FileName:s255 Section:s96 Key:s128 Field:I2 Type:I2","Signature_",[])
table("DrLocator","Signature_:s72 Parent:S72 Path:S255 Depth:I2","Signature_ Parent Path",[])
table("RegLocator","Signature_:s72 Root:i2 Key:s255 Name:S255 Type:i2","Signature_",
      [("SavedFolder",1,r"Software\SparrowChat\Files","Location",18)])
table("AppSearch","Property:s72 Signature_:s72","Property Signature_",[("SAVEDFOLDER","SavedFolder")])
table("CustomAction","Action:s72 Type:i2 Source:S72 Target:S255","Action",[("RestoreFolder",51,"APPDIR","[SAVEDFOLDER]"),("UnregisterVR",82,"F001","-uninstall")])
seq="FindRelatedProducts:25 AppSearch:50 RestoreFolder:60 LaunchConditions:100 CostInitialize:800 FileCost:900 CostFinalize:1000 InstallValidate:1400 InstallInitialize:1500 RemoveExistingProducts:1510 ProcessComponents:1600 UnpublishFeatures:1800 UnregisterVR:2000 RemoveShortcuts:3200 RemoveFiles:3500 InstallFiles:4000 CreateShortcuts:4500 WriteRegistryValues:5000 RegisterUser:6000 RegisterProduct:6100 PublishFeatures:6300 PublishProduct:6400 InstallFinalize:6600"
seq=seq.replace("RemoveShortcuts:3200","RemoveRegistryValues:2600 RemoveShortcuts:3200")
cols="Action:s72 Condition:S255 Sequence:I2"
table("InstallExecuteSequence",cols,"Action",[(a,'REMOVE="ALL" AND NOT UPGRADINGPRODUCTCODE' if a=="UnregisterVR" else "Installed AND SAVEDFOLDER" if a=="RestoreFolder" else "",n) for a,n in (v.split(":") for v in seq.split())])
table("InstallUISequence",cols,"Action",[("FindRelatedProducts","",25),("AppSearch","",50),("RestoreFolder","Installed AND SAVEDFOLDER",60),("LaunchConditions","",100),("CostInitialize","",800),("FileCost","",900),("CostFinalize","",1000),("ExecuteAction","",1300)])
table("AdminExecuteSequence",cols,"Action",[(a,"",n) for a,n in (v.split(":") for v in "CostInitialize:800 FileCost:900 CostFinalize:1000 InstallValidate:1400 InstallInitialize:1500 InstallAdminPackage:3900 InstallFiles:4000 InstallFinalize:6600".split())])
stream("payload.cab",out/"payload.cab")
check(api.MsiDatabaseCommit(db));api.MsiCloseHandle(db)
check(api.MsiVerifyPackageW(str(tmp)))
# Exercise the real lookup on the committed database, without running any
# installation sequence or using installed product state. Schema errors such
# as MSI 2228 are invisible to MsiVerifyPackage and cabinet verification.
session=D()
previous_ui=api.MsiSetInternalUI(2,None)
try:
    check(api.MsiOpenPackageExW(str(tmp),1,c.byref(session)))
    check(api.MsiDoActionW(session,"AppSearch"))
    print("Windows Installer AppSearch passed")
finally:
    if session.value:api.MsiCloseHandle(session)
    api.MsiSetInternalUI(previous_ui,None)
# Read back the embedded cabinet via the MSI database, not the source cabinet.
check(api.MsiOpenDatabaseW(str(tmp),None,c.byref(db)))
view=D()
check(api.MsiDatabaseOpenViewW(db,"SELECT "+chr(96)+"Data"+chr(96)+" FROM "+chr(96)+"_Streams"+chr(96)+" WHERE "+chr(96)+"Name"+chr(96)+"='payload.cab'",c.byref(view)))
check(api.MsiViewExecute(view,0))
rec=D()
check(api.MsiViewFetch(view,c.byref(rec)))
with open("check.cab","wb") as checkfile:
    buf=c.create_string_buffer(65536)
    while True:
        size=D(len(buf))
        check(api.MsiRecordReadStream(rec,1,buf,c.byref(size)))
        if size.value==0:break
        checkfile.write(buf.raw[:size.value])
for obj in (rec,view,db):api.MsiCloseHandle(obj)
import tempfile
from shutil import copyfile
with tempfile.TemporaryDirectory(dir=out) as scratch:
    subprocess.run(["expand.exe","-F:*","check.cab",scratch],check=True,stdout=subprocess.DEVNULL)
    assert {item.name.upper() for item in Path(scratch).iterdir()}==set(sources)
    sample=out/"Extracted"
    for fid,original in sources.items():
        actual=Path(scratch)/fid
        if hashlib.sha256(actual.read_bytes()).digest()!=hashlib.sha256(original.read_bytes()).digest():
            raise RuntimeError("Cabinet mismatch: "+fid)
        path=sample/(original.relative_to(src) if original.is_relative_to(src) else original.name)
        path.parent.mkdir(parents=True,exist_ok=True)
        copyfile(actual,path)
print("Embedded files verified",len(sources))
tmp.replace(target)
print(target,len(files),target.stat().st_size)
exe=repo/"BuildInstaller"/("SparrowChat-Setup-"+version+"-x64.exe")
exe.parent.mkdir(exist_ok=True)
subprocess.run(["cmd.exe","/d","/c","Tools\\Installer\\compile.cmd"],cwd=repo,check=True)
subprocess.run([out/"setup.exe","/verify"],cwd=out,check=True,timeout=30)
(out/"setup.exe").replace(exe)
print(exe,exe.stat().st_size)
