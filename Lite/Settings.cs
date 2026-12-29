using System;
using System.Linq;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

sealed partial class App {
    static async Task<string> TestSpeech(Options cfg,System.Collections.Generic.Queue<byte[]> clips,CancellationToken ct,System.Net.Http.HttpClient http=null){
        ct.ThrowIfCancellationRequested();
        if(clips.Count==0)return "未检测到声音，未上传。请检查默认麦克风。";
        using(var pcm=new MemoryStream()){
            foreach(var wav in clips)pcm.Write(wav,44,wav.Length-44);
            var answer=await CloudApi.Run(cfg,null,Microphone.Wave(pcm.ToArray()),ct,http).ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(answer)?"未识别到文字，请重试":"识别结果  "+answer.Trim();
        }
    }
    Options options=new Options();
    bool configuring;
    Form desktopSettings;
    bool settingsClosePending,settingsCloseQueued;
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool IsWindowEnabled(IntPtr handle);
    void CloseDesktopSettingsOnWake(bool wasRequested,bool requested){
        var f=desktopSettings;
        bool open=f!=null && !f.IsDisposed && f.IsHandleCreated;
        if(ShouldCloseDesktopSettings(wasRequested,requested,open))settingsClosePending=true;
        if(!open || !settingsClosePending || settingsCloseQueued || !IsWindowEnabled(f.Handle))return;
        settingsCloseQueued=true;
        f.BeginInvoke((Action)(()=>{
            settingsCloseQueued=false;
            if(f!=desktopSettings || f.IsDisposed || !IsWindowEnabled(f.Handle))return;
            settingsClosePending=false;
            f.Close(); // Cancel the unsaved draft; do not activate the Save button.
        }));
    }
    static bool ShouldCloseDesktopSettings(bool wasRequested,bool requested,bool open)=>open && !wasRequested && requested;
    void Settings(){
        if(configuring)return;
        if(Quick)PauseQuick();else StopFeatures();
        CancelLeft();ClearCode();repeat.Stop();ResetStroke();configuring=true;
        try{
            using(var titleFont=new Font(Font.FontFamily,14,FontStyle.Bold))
            using(var f=new Form{Text=Options.InstanceName+" · 设置",Font=Font,BackColor=Ink,ForeColor=Color.White,
                StartPosition=FormStartPosition.CenterScreen,ClientSize=new Size(800,468),FormBorderStyle=FormBorderStyle.FixedDialog,
                MaximizeBox=false,MinimizeBox=false,Icon=Icon})
            using(var token=new CancellationTokenSource()){
                Label Caption(Control parent,string text,int x,int y,int width,Color color){
                    var a=new Label{Text=text,ForeColor=color,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
                    a.SetBounds(x,y,width,28);parent.Controls.Add(a);return a;
                }
                Button ButtonAt(Control parent,string title,int x,int y,int width){
                    var b=Setup(new Button(),title,x,width);b.Top=y;parent.Controls.Add(b);return b;
                }
                TextBox Field(Control parent,string title,string value,int x,int y,int width=268){
                    var caption=Caption(parent,title,x,y,width,Muted);
                    var b=new TextBox{Tag=caption,Text=value,BackColor=Slate,ForeColor=Color.White,BorderStyle=BorderStyle.FixedSingle};
                    b.SetBounds(x,y+32,width,28);parent.Controls.Add(b);return b;
                }
                ComboBox Pick(Control parent,string title,string[] items,int index,int x,int y,int width=268){
                    Caption(parent,title,x,y,width,Muted);
                    var box=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,BackColor=Slate,ForeColor=Color.White,FlatStyle=FlatStyle.Flat};
                    box.Items.AddRange(items);box.SelectedIndex=index;box.SetBounds(x,y+32,width,30);parent.Controls.Add(box);return box;
                }
                const string ali="https://dashscope.aliyuncs.com/compatible-mode/v1",deep="https://api.deepseek.com",
                    silicon="https://api.siliconflow.cn/v1",open="https://api.openai.com/v1";
                ComboBox ModelField(Control parent,string title,string value,int x,int y,int width=268){
                    Caption(parent,title,x,y,117,Muted);
                    var box=new ComboBox{DropDownStyle=ComboBoxStyle.DropDown,Text=value,
                        ForeColor=Color.White,BackColor=Slate,FlatStyle=FlatStyle.Flat,DropDownWidth=390,MaxDropDownItems=10};
                    box.SetBounds(x,y+32,width,30);parent.Controls.Add(box);return box;
                }
                var hint=Caption(f,"",198,411,350,Muted);
                ComboBox Presets(Control parent,string title,int y,int width,TextBox address,ComboBox name,TextBox secret,
                    params (string label,string endpoint,string model)[] entries){
                    var fetch=ButtonAt(parent,"获取模型列表",422,y,144);fetch.Height=28;
                    bool Free()=>Array.Exists(entries,x=>x.endpoint==Options.IndexUrl) && Options.PublicIndex(address.Text);
                    var freeNotice=Caption(parent,"",0,secret.Top-28,Math.Min(566,secret.Width),Teal);
                    freeNotice.Height=54;
                    void UpdateAccess(){
                        bool free=Free();
                        fetch.Text=free?"可用模型":"获取模型列表";
                        ((Label)secret.Tag).Visible=secret.Visible=!free;
                        freeNotice.Visible=free;
                        freeNotice.Text=title.StartsWith("视觉")?"哔哩哔哩免费接口 · 无需密钥\n仅将框选图片和翻译偏好发送至哔哩哔哩。":
                            "哔哩哔哩免费接口 · 无需密钥\n翻译时发送原文、翻译偏好和已启用的聊天上下文。";
                    }
                    address.TextChanged+=(s,e)=>UpdateAccess();
                    UpdateAccess();
                    CancellationTokenSource pending=null;
                    void ResetList(){
                        pending?.Cancel();
                        if(name.Items.Count==0)return;
                        string manual=name.Text;name.Items.Clear();name.Text=manual;
                    }
                    address.TextChanged+=(s,e)=>ResetList();
                    secret.TextChanged+=(s,e)=>ResetList();
                    name.EnabledChanged+=(s,e)=>fetch.Enabled=name.Enabled;
                    parent.VisibleChanged+=(s,e)=>{if(!parent.Visible)pending?.Cancel();};
                    fetch.Click+=async(s,e)=>{
                        if(pending!=null){pending.Cancel();return;}
                        if(Free()){
                            name.Items.Clear();
                            if(!title.StartsWith("视觉"))name.Items.Add(Options.IndexChat);
                            name.Items.AddRange(new[]{"Index-Translate-9B",Options.IndexVision,"Index-Translate-2B"});
                            hint.Text="哔哩哔哩 · 常用公开模型，也可手动填写";
                            name.Focus();name.DroppedDown=true;return;
                        }
                        using(var request=CancellationTokenSource.CreateLinkedTokenSource(token.Token)){
                            pending=request;request.CancelAfter(15000);fetch.Text="取消获取";
                            try{
                                var ids=await CloudApi.Models(address.Text,secret.Text,request.Token);
                                if(f.IsDisposed || request.IsCancellationRequested || !fetch.Visible)return;
                                string manual=name.Text;
                                name.BeginUpdate();
                                try{name.Items.Clear();name.Items.AddRange(ids);name.Text=manual;}
                                finally{name.EndUpdate();}
                                hint.Text="共 "+ids.Length+" 个模型，请选择支持当前功能的模型";
                                if(name.Enabled){name.Focus();name.DroppedDown=true;}
                            }catch(Exception ex){
                                if(!f.IsDisposed && fetch.Visible)hint.Text=request.IsCancellationRequested?"获取已取消或超时":CloudApi.Describe(ex);
                            }finally{pending=null;if(!f.IsDisposed)fetch.Text=Free()?"可用模型":"获取模型列表";}
                        }
                    };
                    int Match()=>Array.FindIndex(entries,x=>x.endpoint==address.Text.Trim().TrimEnd('/') && x.model==name.Text.Trim())+1;
                    var namesList=new string[entries.Length+1];namesList[0]="自定义";
                    for(int i=0;i<entries.Length;i++)namesList[i+1]=entries[i].label;
                    var pick=Pick(parent,title,namesList,Match(),0,y,width);
                    pick.DropDownWidth=Math.Max(width,285);
                    bool updating=false;
                    void Reflect(){
                        if(updating)return;
                        updating=true;pick.SelectedIndex=Match();updating=false;
                    }
                    pick.SelectedIndexChanged+=(s,e)=>{
                        if(updating || pick.SelectedIndex<=0)return;
                        var item=entries[pick.SelectedIndex-1];
                        updating=true;address.Text=item.endpoint;name.Text=item.model;updating=false;
                    };
                    address.TextChanged+=(s,e)=>{secret.Clear();Reflect();};
                    name.TextChanged+=(s,e)=>Reflect();
                    return pick;
                }
                var side=new Panel{BackColor=Slate};side.SetBounds(0,0,166,468);f.Controls.Add(side);
                Caption(side,Options.PreviewBuild?"雀语 · 测试版":"SparrowChat",16,19,145,Teal);
                var pages=new Panel[7];var tabs=new Button[7];
                int currentPage=0;
                void Page(int n){
                    currentPage=n;
                    hint.Text="";hint.Visible=n!=0;
                    hint.Bounds=n==1 || n==4?new Rectangle(354,398,194,54):new Rectangle(198,411,350,28);
                    for(int i=0;i<pages.Length;i++){
                        pages[i].Visible=n==i;tabs[i].BackColor=n==i?Ink:Slate;tabs[i].ForeColor=n==i?Teal:Color.White;
                    }
                }
                var titles=new[]{"键盘","翻译","语音","按键","拍照翻译","帮助","常用语"};
                var sidebarOrder=new[]{0,3,6,1,2,4,5};
                for(int row=0;row<sidebarOrder.Length;row++){
                    int i=sidebarOrder[row],n=i;
                    var p=pages[i]=new Panel();p.SetBounds(198,14,576,380);f.Controls.Add(p);
                    if(i!=0)Caption(p,titles[i],0,0,250,Color.White).Font=titleFont;
                    var tab=tabs[i]=ButtonAt(side,titles[i],12,72+row*52,142);tab.Height=43;
                    tab.Click+=(s,e)=>Page(n);
                }
                var phraseFields=new TextBox[8];
                var copyPhrase=new CheckBox{Text="选中后同时复制到系统剪贴板",Checked=options.CopyPhrase};
                copyPhrase.SetBounds(302,0,270,30);pages[6].Controls.Add(copyPhrase);
                for(int i=0;i<8;i++){
                    int y=43+37*i;
                    Caption(pages[6],(i+1).ToString(),0,y,30,Teal);
                    var entry=phraseFields[i]=new TextBox{MaxLength=PhraseLimit,Text=options.Phrases[i]??"",
                        BackColor=Slate,ForeColor=Ice,BorderStyle=BorderStyle.FixedSingle};
                    entry.SetBounds(32,y,534,29);pages[6].Controls.Add(entry);
                }
                var enginePick=Pick(pages[0],"中文输入引擎",EngineNames,options.ChineseEngine,0,0);
                var keyboard=Pick(pages[0],"中文键盘布局",LayoutNames,LayoutIndex(layout),297,0,269);
                var demo=new LayoutDemo();
                if(testing)demo.TestTime=3.7f;
                demo.SetBounds(0,70,566,204);pages[0].Controls.Add(demo);
                void PreviewLayout()=>demo.SelectLayout(LayoutIds[keyboard.SelectedIndex]);
                keyboard.SelectedIndexChanged+=(s,e)=>PreviewLayout();PreviewLayout();
                var typing=new CheckBox{Text="同步 VRChat 正在输入状态（需开启 OSC）",Checked=options.Typing};
                typing.SetBounds(0,315,324,30);pages[0].Controls.Add(typing);
                Caption(pages[0],"OSC 目标端口",338,315,119,Muted);
                var port=new NumericUpDown{Minimum=1,Maximum=65535,Value=options.OscPort,
                    BackColor=Slate,ForeColor=Color.White,TextAlign=HorizontalAlignment.Center};
                port.SetBounds(460,315,106,30);pages[0].Controls.Add(port);
                var claim=new CheckBox{Text="启用 SteamVR 叠加层全局输入，键盘展开时屏蔽冲突操作",Checked=!options.ShareInput};
                claim.SetBounds(0,345,560,30);pages[0].Controls.Add(claim);
                var notify=new CheckBox{Text="发送消息时播放提示音（需对方已开启）",Checked=!options.MuteChatSound};
                // Keep the last row left of the footer buttons without extending the full-width page over them.
                pages[0].Height=claim.Bottom;
                notify.SetBounds(pages[0].Left+claim.Left,pages[0].Bottom,350,30);
                notify.Visible=false;f.Controls.Add(notify);
                pages[0].VisibleChanged+=(s,e)=>notify.Visible=pages[0].Visible;
                var claimHint=new ToolTip();
                claimHint.SetToolTip(port,"VRChat 的 OSC 接收端口，默认 9000。聊天和输入状态均发送到本机。");
                f.Disposed+=(s,e)=>claimHint.Dispose();
                var modelHint=Caption(pages[0],"",0,279,566,Muted);
                var download=ButtonAt(pages[0],"下载模型",324,277,126);
                var import=ButtonAt(pages[0],"本地导入",458,277,108);
                var testCurrent=ButtonAt(pages[0],"测试当前输入法",416,277,150);
                testCurrent.Click+=(s,e)=>TestPanelIme(f);
                CancellationTokenSource transfer=null;
                void EngineView(){
                    if(transfer!=null)return;
                    bool full=enginePick.SelectedIndex==FullEngine;
                    bool installed=full && ModelStore.Location()!=null;
                    download.Visible=import.Visible=full && !installed;
                    bool current=enginePick.SelectedIndex==CurrentEngine;
                    testCurrent.Visible=current;
                    modelHint.Width=current?409:full && !installed?318:566;
                    modelHint.Text=full?(installed?"完整语言模型已安装，保存后启用整句联想增强。":"增强整句联想，需下载约 366 MiB。"):
                        enginePick.SelectedIndex==LightEngine?"随程序提供，使用基础词库进行离线组句。":
                        enginePick.SelectedIndex==CurrentEngine ?
                        "当前："+PanelIme.Describe()+(currentEngine==LightEngine && options.ChineseEngine==CurrentEngine?
                            "。已转离线拼音，保存可重试。":"。失焦或不兼容时转离线拼音。"):
                        currentEngine==LightEngine && options.ChineseEngine==WindowsEngine ?
                        "微软拼音不可用，当前使用离线拼音（轻量版）。保存可重试。":
                        "使用 Windows 拼音转换，不可用时自动切换到离线拼音（轻量版）。";
                }
                enginePick.SelectedIndexChanged+=(s,e)=>EngineView();
                f.Activated+=(s,e)=>{if(enginePick.SelectedIndex==CurrentEngine)EngineView();};
                f.InputLanguageChanged+=(s,e)=>{if(enginePick.SelectedIndex==CurrentEngine)EngineView();};
                EngineView();
                bool explicitlyEnabled=false;
                void ShowClaim(){
                    string explanation=!claim.Checked?"关闭后仅停用本输入法的接管，不修改 SteamVR 全局设置。":
                        steam==null?"连接 SteamVR 后会自动检查权限。":
                        steam.CheckPriority()?"SteamVR 已允许叠加层全局输入。":
                        steam.PriorityOff?(askedPriority && !explicitlyEnabled?"全局输入未开启，重新勾选并保存可再次申请。":"全局输入尚未开启，保存后可确认开启。"):"无法读取权限，请检查 SteamVR 开发者设置。";
                    claimHint.SetToolTip(claim,explanation);
                }
                claim.CheckedChanged+=(s,e)=>{explicitlyEnabled=claim.Checked;ShowClaim();};
                pages[0].VisibleChanged+=(s,e)=>{if(pages[0].Visible)ShowClaim();};
                ShowClaim();
                var mappings=new ComboBox[PadMap.Buttons.Length];
                for(int i=0;i<mappings.Length;i++){
                    int x=i%2*298,y=48+i/2*79;
                    mappings[i]=Pick(pages[3],PadMap.Buttons[i],PadMap.Names,PadMap.Index(options.Buttons[i]),x,y);
                }
                if(Options.PreviewBuild){
                    mappings[5].Items[0]="显示 / 收起测试键盘";
                    mappings[5].SelectedIndex=0;mappings[5].Enabled=false;
                }
                var defaults=ButtonAt(pages[3],"恢复默认按键",298,315,268);
                defaults.Click+=(s,e)=>{
                    var standard=PadMap.Default();
                    for(int i=0;i<mappings.Length;i++)mappings[i].SelectedIndex=PadMap.Index(standard[i]);
                };
                var help=new Panel{AutoScroll=true};help.SetBounds(0,44,570,335);pages[5].Controls.Add(help);
                int helpY=0;
                void Section(string title,params string[] lines){
                    Caption(help,title,0,helpY,535,Teal);helpY+=27;
                    foreach(string line in lines){Caption(help,line,0,helpY,536,Color.White);helpY+=24;}
                    helpY+=7;
                }
                if(Options.PreviewBuild)Section("测试版快捷键",
                    "按下左摇杆显示或收起测试键盘，拨动摇杆选词。",
                    "测试版不加入自启动，退出后仍可使用正式版的快捷键。");
                else Section("绑定键盘快捷键",
                    "在 SteamVR 仪表盘打开「雀语输入法」，点击「打开 SteamVR 按键绑定」，",
                    "为「显示或隐藏键盘」绑定按键。",
                    "首次连接 SteamVR 后，雀语会自动加入 SteamVR 启动项。");
                Section("使用当前输入法",
                    "先切到中文全拼，再到键盘页测试。雀语会在聚焦的输入框内模拟拼音按键并读取候选。",
                    "面板失焦、输入法不提供候选或超时，会暂用离线拼音（轻量版）。",
                    "收起再展开键盘可重试。第三方输入法的云候选和隐私设置由其自身管理。");
                Section("快捷语音",
                    Options.PreviewBuild?"键盘收起时按右摇杆开始语音，再按一次发送。":"在 SteamVR 中绑定「快捷语音输入」，触发一次开始，再触发一次发送。",
                    "长按也只触发一次，松开不会发送。快捷语音期间不接管游戏按键。",
                    "展开键盘可结束听写并编辑文字，不会自动发送。",
                    "编辑前按「返回 / 取消」可撤回刚才的语音，保留原草稿。");
                Section("自动翻译",
                    "在翻译页启用后，用轮盘的翻译按钮选择发送语言。每次启动默认英语。",
                    "发送时会将消息交给所选翻译服务，收起键盘后仍会继续发送。",
                    "在「翻译偏好」中可调整表达方式，或关闭向翻译服务发送最近 5 条原文。");
                Section("识屏翻译",
                    "长译文用右摇杆上下翻页，持续推动可连续翻页。选音节时优先选音。",
                    "隐藏全文可保留悬浮窗。按取消键关闭悬浮窗并清除结果，下次重新框选。");
                Section("调整键盘",
                    "按住握柄键拖动键盘。同时按住两侧握柄键，双手拉开可放大，靠拢可缩小。",
                    "双击右手柄的握柄键，键盘会回到右手边并恢复默认大小。");
                Section("输入与选词",
                    "右手柄离键盘较远时用射线指向按键，贴近时自动切换为触摸模式。",
                    "筷字与蜂窝滑动按住右扳机滑动。小鹤双拼逐键点击。",
                    "蜂窝摇杆点首键后用右摇杆续拼，退格逐级返回。",
                    "左摇杆回中确认。按左扳机后可继续拨动并用扳机确认，回中不重复选择。",
                    "点击预览文字可移动光标。");
                Caption(help,"数字键盘也能做简单计算。输入算式后按 =，例如 12+3 会替换为 15。",0,helpY-7,536,Color.White);
                var guide=new Panel();guide.SetBounds(0,44,570,334);pages[5].Controls.Add(guide);
                var basics=ButtonAt(pages[5],"使用说明",294,0,126);
                var keysGuide=ButtonAt(pages[5],"获取 API Key",428,0,138);
                void HelpPage(bool keys){
                    help.Visible=!keys;guide.Visible=keys;hint.Text="";
                    basics.BackColor=keys?Slate:Mint;basics.ForeColor=keys?Ice:Deep;
                    keysGuide.BackColor=keys?Mint:Slate;keysGuide.ForeColor=keys?Deep:Ice;
                }
                basics.Click+=(s,e)=>HelpPage(false);keysGuide.Click+=(s,e)=>HelpPage(true);HelpPage(false);
                var how=new TextBox{ReadOnly=true,Multiline=true,BorderStyle=BorderStyle.None,BackColor=Ink,ForeColor=Ice,
                    Text=string.Join(Environment.NewLine,new[]{
                        "1. 复制下方网址，在浏览器登录或注册，按提示完成认证。",
                        "2. 在密钥管理页创建 API Key，复制并妥善保存，切勿分享。",
                        "3. 选对应平台的模型预设，粘贴密钥，测试成功后保存。",
                        "文字和拍照可选哔哩哔哩免费预设，无需申请密钥。",
                        "免费语音推荐：硅基流动 · SenseVoiceSmall。价格以平台为准。"})};
                how.SetBounds(0,0,565,116);guide.Controls.Add(how);
                void KeyLink(int row,string provider,string link){
                    int y=120+row*42;
                    Caption(guide,provider,0,y,117,Teal);
                    var box=new TextBox{ReadOnly=true,Text=link,BackColor=Slate,ForeColor=Ice,BorderStyle=BorderStyle.FixedSingle};
                    box.SetBounds(118,y,365,30);guide.Controls.Add(box);
                    var copy=ButtonAt(guide,"复制",489,y-2,74);copy.Height=32;
                    copy.Click+=(s,e)=>{
                        try{Clipboard.SetText(link);hint.Text=provider+"网址已复制";}
                        catch(System.Runtime.InteropServices.ExternalException){box.Focus();box.SelectAll();hint.Text="请按 Ctrl+C 复制网址";}
                    };
                }
                KeyLink(0,"智谱","https://open.bigmodel.cn/usercenter/apikeys");
                KeyLink(1,"百炼·北京","https://bailian.console.aliyun.com/?tab=model#/api-key");
                KeyLink(2,"DeepSeek","https://platform.deepseek.com/api_keys");
                KeyLink(3,"硅基流动","https://cloud.siliconflow.cn/account/ak");
                KeyLink(4,"OpenAI","https://platform.openai.com/api-keys");
                Panel TranslationPage(Panel host){
                    var fields=new Panel{Dock=DockStyle.Fill};
                    fields.Controls.Add(host.Controls[0]);
                    host.Controls.Add(fields);
                    return fields;
                }
                var photo=TranslationPage(pages[4]);
                var vision=Pick(photo,"翻译方式",new[]{"Windows OCR","视觉 API 直译"},options.Vision?1:0,0,44,165);
                var destination=Pick(photo,"默认翻译目标",StandardTargets,DefaultTarget(options.ScanTarget),408,44,158);
                var localPanel=new Panel();localPanel.SetBounds(0,0,574,378);photo.Controls.Add(localPanel);
                var aiPanel=new Panel();aiPanel.SetBounds(0,0,574,378);photo.Controls.Add(aiPanel);
                var visionModel=ModelField(aiPanel,"模型名称",options.VisionModel,298,114,268);
                var visionUrl=Field(aiPanel,"API 地址",options.VisionUrl,0,184,566);
                var visionKey=Field(aiPanel,"API Key",options.VisionKey,0,254,566);
                visionKey.UseSystemPasswordChar=true;
                var imagePreset=Presets(aiPanel,"视觉模型预设",114,268,visionUrl,visionModel,visionKey,
                    ("智谱 · GLM-4.6V-Flash",Options.Zhipu,"glm-4.6v-flash"),
                    ("通义千问 · VL Plus",ali,"qwen3-vl-plus"),("DeepSeek · Flash",deep,"deepseek-flash"),
                    ("OpenAI · GPT-4.1 mini",open,"gpt-4.1-mini"),
                    ("哔哩哔哩 · 免费读图 35B",Options.IndexUrl,Options.IndexVision));
                Caption(aiPanel,"仅上传框选区域的图片。",180,76,218,Muted);
                var checkImage=ButtonAt(aiPanel,"测试读图翻译",0,337,145);
                var imageStatus=Caption(aiPanel,"发送测试图片，可能产生 API 费用。",158,339,408,Muted);
                void ImageHint()=>imageStatus.Text=Options.PublicIndex(visionUrl.Text)?"向哔哩哔哩发送测试图片。":"发送测试图片，可能产生 API 费用。";
                visionUrl.TextChanged+=(s,e)=>ImageHint();ImageHint();
                var source=Pick(localPanel,"默认识别语言",new[]{"正在读取…"},0,180,44,213);
                source.DropDownWidth=300;
                source.Enabled=false;
                var languageStatus=Caption(localPanel,"",0,125,565,Teal);
                Caption(localPanel,"需要识别其他语言？",0,173,560,Color.White);
                Caption(localPanel,"在 Windows 语言设置中添加所需语言，安装语言包和可用的 OCR 组件。",0,204,570,Muted);
                Caption(localPanel,"安装完成后刷新列表。无需更改 Windows 的显示语言。",0,232,570,Muted);
                var openLanguages=ButtonAt(localPanel,"打开 Windows 语言设置",0,276,270);
                var refresh=ButtonAt(localPanel,"刷新列表",298,276,268);
                Caption(localPanel,"在本机识别图片，仅上传选区文字。",0,331,568,Muted);
                openLanguages.Click+=(s,e)=>{
                    try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:regionlanguage"){UseShellExecute=true});}
                    catch{languageStatus.Text="请打开 Windows 设置 → 时间和语言 → 语言和区域。";}
                };
                string[] tags=null;
                string SourceTag()=>tags!=null && source.SelectedIndex>=0 && source.SelectedIndex<tags.Length?
                    tags[source.SelectedIndex]:options.ScanLanguage;
                void FillSources(string[] found){
                    string prior=SourceTag();
                    tags=found;source.Items.Clear();
                    foreach(string tag in tags)source.Items.Add(LocalName(tag)+"  ·  "+tag);
                    if(tags.Length==0)source.Items.Add("暂无可用语言");
                    source.SelectedIndex=DefaultSource(tags,prior);source.Enabled=tags.Length>0;
                    languageStatus.Text=tags.Length==0?"未检测到可用的 Windows OCR 组件。":
                        "Windows OCR 可识别 "+tags.Length+" 种语言。框选页可临时切换。";
                    installedOcr=tags.Length==0?null:tags;
                }
                async void RefreshSources(){
                    if(!refresh.Enabled)return;
                    refresh.Enabled=false;languageStatus.Text="正在读取 Windows OCR 语言…";
                    try{
                        var found=await System.Threading.Tasks.Task.Run(OcrLanguages);
                        if(!f.IsDisposed && !token.IsCancellationRequested)FillSources(found);
                    }catch{if(!f.IsDisposed)languageStatus.Text="读取失败，请检查 Windows OCR 组件后刷新。";}
                    finally{if(!f.IsDisposed)refresh.Enabled=true;}
                }
                refresh.Click+=(s,e)=>RefreshSources();
                Control[] AttachFields(Panel group){
                    var fields=new Control[group.Controls.Count];group.Controls.CopyTo(fields,0);
                    photo.Controls.AddRange(fields);group.Dispose();return fields;
                }
                var aiFields=AttachFields(aiPanel);var localFields=AttachFields(localPanel);
                void PhotoMode(){
                    if(currentPage==4)hint.Text="";
                    foreach(var field in aiFields)field.Visible=vision.SelectedIndex==1;
                    foreach(var field in localFields)field.Visible=vision.SelectedIndex==0;
                    if(vision.SelectedIndex==0 && photo.Visible && tags==null && !testing)RefreshSources();
                }
                vision.SelectedIndexChanged+=(s,e)=>PhotoMode();photo.VisibleChanged+=(s,e)=>PhotoMode();PhotoMode();
                var t=TranslationPage(pages[1]);var v=pages[2];t.AutoScroll=true;
                var automatic=new CheckBox{Text="发送时自动翻译",Checked=options.AutoTranslate};
                automatic.SetBounds(0,338,268,32);
                claimHint.SetToolTip(automatic,"通过轮盘选择目标语言，收起键盘后继续翻译并发送。");
                var replaceText=new CheckBox{Text="翻译后用译文替换原文",Checked=!options.AppendTranslation};
                replaceText.SetBounds(298,338,268,32);
                var model=ModelField(t,"模型名称",options.Chat,298,36);
                var url=Field(t,"API 地址",options.Url,0,99,566);
                var key=Field(t,"API Key",options.Key,0,162,566);key.UseSystemPasswordChar=true;
                var service=Presets(t,"翻译模型预设",36,268,url,model,key,
                    ("智谱 · GLM-4-Flash",Options.Zhipu,"glm-4-flash"),("智谱 · GLM-4.7-Flash",Options.Zhipu,"glm-4.7-flash"),
                    ("通义千问 · Plus",ali,"qwen-plus"),("通义千问 · Turbo",ali,"qwen-turbo"),
                    ("DeepSeek · Flash",deep,"deepseek-flash"),("DeepSeek · Pro",deep,"deepseek-v4-pro"),
                    ("OpenAI · GPT-4.1 mini",open,"gpt-4.1-mini"),
                    ("哔哩哔哩 · 免费翻译 9B",Options.IndexUrl,Options.IndexChat));
                var target=Pick(t,"轮盘第八格 · 自定义语言",CustomLanguages,0,0,225);
                target.DropDownStyle=ComboBoxStyle.DropDown;target.Text=CustomLanguage(options.Target);
                claimHint.SetToolTip(target,"选择或输入语言名称。第八格默认为德语，前七格固定。");
                Caption(t,"温度",298,225,200,Muted);
                var temp=new NumericUpDown{DecimalPlaces=2,Increment=.1m,Minimum=.01m,Maximum=1,Value=Math.Max(.01m,Math.Min(1,options.Temperature)),ForeColor=Color.White,BackColor=Slate};
                temp.SetBounds(298,257,268,30);t.Controls.Add(temp);
                var test=ButtonAt(t,"测试翻译",0,293,114);
                var result=Caption(t,"发送一句问候语，可能产生 API 费用。",128,295,440,Muted);
                t.Controls.Add(automatic);t.Controls.Add(replaceText);
                var mode=Pick(v,"语音输入类型",new[]{"Windows 语音识别","API 语音识别","第三方语音输入法","Google 语音识别"},options.ThirdParty?2:options.GoogleSpeech?3:options.Cloud?1:0,0,44,215);
                var trigger=Pick(v,"激活方式",new[]{"按住说话","按下切换","自动结束"},options.VoiceTriggerMode,230,44,145);
                var windows=Caption(v,"使用 Windows 在线听写，文字随识别结果更新。",0,128,566,Muted);
                var note=Caption(v,"使用当前系统输入语言，听写时自动聚焦输入面板。",0,162,566,Muted);
                var api=new Panel();api.SetBounds(0,114,576,265);v.Controls.Add(api);

                var google=new Panel();google.SetBounds(0,0,570,214);api.Controls.Add(google);
                var voiceTags=new[]{"zh-CN","zh-TW","yue-Hant-HK","en-US","ja-JP","ko-KR","fr-FR","de-DE","es-ES"};
                var spokenLang=Pick(google,"识别语言",new[]{"普通话","中文（台湾）","粤语","英语","日语","韩语","法语","德语","西班牙语"},
                    Math.Max(0,Array.IndexOf(voiceTags,options.GoogleLanguage)),0,0);
                Caption(google,"录音将通过未加密的 HTTP 发送给 Google，请勿口述敏感信息。",0,83,566,Muted);
                Caption(google,"使用旧版共享接口，无需填写密钥，可能限流或停止服务。",0,126,566,Muted);
                google.BringToFront();
                var speech=ModelField(api,"模型名称",options.Speech,298,0);
                var audioUrl=Field(api,"API 地址",options.VoiceUrl,0,70,566);
                var audioKey=Field(api,"API Key",options.VoiceKey,0,140,566);audioKey.UseSystemPasswordChar=true;
                var asr=Presets(api,"语音模型预设",0,268,audioUrl,speech,audioKey,
                    ("智谱 · GLM-ASR",Options.Zhipu,"glm-asr-2512"),
                    ("硅基流动 · SenseVoiceSmall",silicon,"FunAudioLLM/SenseVoiceSmall"),
                    ("硅基流动 · TeleSpeech",silicon,"TeleAI/TeleSpeechASR"),
                    ("OpenAI · Mini Transcribe",open,"gpt-4o-mini-transcribe"));
                var testVoice=ButtonAt(api,"录音测试（3 秒）",0,222,160);
                var voiceResult=Caption(api,"录制并上传默认麦克风的声音，可能产生费用。",170,225,396,Muted);
                CancellationTokenSource voiceTest=null;
                api.VisibleChanged+=(s,e)=>{if(!api.Visible)voiceTest?.Cancel();};
                var third=new Panel();third.SetBounds(0,114,576,265);v.Controls.Add(third);

                var shortcutHeading=Caption(third,"设置激活第三方语音输入法的快捷键",0,0,569,Teal);
                var savedKeys=(Keys)options.VoiceKeyCode;
                var names=Array.ConvertAll(VoiceShortcut.MainKeys,VoiceShortcut.Name);
                var mainKey=Pick(third,"主键",names,Array.IndexOf(VoiceShortcut.MainKeys,savedKeys&Keys.KeyCode),0,29,143);
                CheckBox Modifier(string name,Keys flag,int x){
                    var check=new CheckBox{Text=name,Checked=(savedKeys&flag)!=0};
                    check.SetBounds(x,60,74,28);third.Controls.Add(check);return check;
                }
                Caption(third,"组合键（可多选）",164,29,248,Muted);
                var ctrl=Modifier("Ctrl",Keys.Control,164);
                var alt=Modifier("Alt",Keys.Alt,243);
                var shift=Modifier("Shift",Keys.Shift,318);
                var capture=ButtonAt(third,"录制快捷键",405,58,161);
                var example=Caption(third,"",0,106,566,Teal);
                var voiceHelp=new[]{
                    Caption(third,"按住说话模式在语音输入期间会持续按住快捷键",0,143,569,Muted),
                    Caption(third,"按下切换模式在语音开始和结束时各发送一次快捷键",0,180,569,Muted),
                    Caption(third,"自动结束模式开启语音输入即发送一次快捷键",0,217,569,Muted)
                };
                foreach(var line in voiceHelp){line.Height=35;line.AutoEllipsis=false;}
                Keys Combo(){
                    if(mainKey.SelectedIndex<0)return Keys.None;
                    return VoiceShortcut.MainKeys[mainKey.SelectedIndex] | (ctrl.Checked?Keys.Control:0) |
                        (alt.Checked?Keys.Alt:0) | (shift.Checked?Keys.Shift:0);
                }
                bool recording=false;
                void ShowKeys(){
                    if(recording){example.Text="请按组合键，Esc 取消。已被占用的键可手动选。";return;}
                    string chord=(ctrl.Checked?"Ctrl + ":"")+(alt.Checked?"Alt + ":"")+(shift.Checked?"Shift + ":"")+mainKey.Text;
                    example.Text=mainKey.SelectedIndex<0?"请选择或录制快捷键":VoiceShortcut.Valid(Combo())?"当前快捷键    "+chord:"请避开系统窗口快捷键";
                    for(int i=0;i<voiceHelp.Length;i++)voiceHelp[i].ForeColor=i==trigger.SelectedIndex?Teal:Muted;
                }
                void RecordKeys(bool value){
                    recording=value;capture.Text=value?"取消录制":"录制快捷键";
                    f.KeyPreview=value;ShowKeys();
                }
                foreach(var b in new[]{ctrl,alt,shift})b.CheckedChanged+=(s,e)=>ShowKeys();
                mainKey.SelectedIndexChanged+=(s,e)=>ShowKeys();
                trigger.SelectedIndexChanged+=(s,e)=>{ShowKeys();Toggle();};
                capture.Click+=(s,e)=>RecordKeys(!recording);
                capture.LostFocus+=(s,e)=>{if(recording)RecordKeys(false);};
                f.KeyDown+=(s,e)=>{
                    if(!recording)return;
                    e.Handled=e.SuppressKeyPress=true;
                    if(e.KeyCode==Keys.Escape){RecordKeys(false);return;}
                    if(e.KeyCode==Keys.ControlKey || e.KeyCode==Keys.Menu || e.KeyCode==Keys.ShiftKey)return;
                    if(!VoiceShortcut.Valid(e.KeyData)){example.Text="暂不支持这个组合，请换一个主键。";return;}
                    ctrl.Checked=e.Control;alt.Checked=e.Alt;shift.Checked=e.Shift;
                    mainKey.SelectedIndex=Array.IndexOf(VoiceShortcut.MainKeys,e.KeyCode);
                    RecordKeys(false);
                };
                ShowKeys();
                void Toggle(){

                    note.Text=new[]{"按住语音键或持续推向话筒，松开结束。","按一次开始，再按一次结束。","停顿后等待最终文字；也可以再按一次结束。"}[trigger.SelectedIndex];
                    google.Visible=mode.SelectedIndex==3;
                    if(mode.SelectedIndex==3)google.BringToFront();
                    if(voiceTest==null)voiceResult.Text=mode.SelectedIndex==3?"录制并上传默认麦克风的声音。":"录制并上传默认麦克风的声音，可能产生费用。";
                    api.Visible=apiMode();third.Visible=mode.SelectedIndex==2;
                    if(currentPage==2)hint.Text="";
                    windows.Visible=note.Visible=mode.SelectedIndex==0;
                }
                bool apiMode()=>mode.SelectedIndex==1 || mode.SelectedIndex==3;
                void RefreshVoiceChoices(){
                    int selected=(int)Options.VoiceMode(mode.SelectedIndex==2,trigger.SelectedIndex);
                    // Change only the third item; never expose an invalid SelectedIndex
                    // to shortcut preview/validation during mode switches.
                    if(mode.SelectedIndex!=2 && trigger.Items.Count==3){
                        trigger.SelectedIndex=selected;trigger.Items.RemoveAt(2);
                    }else if(mode.SelectedIndex==2 && trigger.Items.Count==2)trigger.Items.Add("自动结束");
                    Toggle();
                }
                mode.SelectedIndexChanged+=(s,e)=>{voiceTest?.Cancel();RefreshVoiceChoices();};
                v.VisibleChanged+=(s,e)=>Toggle();RefreshVoiceChoices();
                var history=new CheckBox{Text="结合最近 5 条已发送消息翻译",Checked=!options.DisableChatHistory};
                TextBox PreferenceEditor(Panel page,bool chat,string value,string defaults){
                    var open=ButtonAt(f,"翻译偏好",198,409,144);
                    open.Visible=page.Visible;
                    page.VisibleChanged+=(s,e)=>open.Visible=page.Visible;
                    var editor=new Panel{BackColor=Ink,Visible=false};
                    var host=page.Parent;editor.Dock=DockStyle.Fill;host.Controls.Add(editor);
                    Caption(editor,chat?"文本翻译偏好":"拍照翻译偏好",0,0,300,Color.White).Font=titleFont;
                    var back=ButtonAt(editor,"返回设置",422,0,144);
                    Caption(editor,chat?"适用于手动翻译和发送时自动翻译。清空后不附加偏好。":
                        "Windows OCR 和视觉 API 共用此偏好。清空后不附加偏好。",0,43,566,Muted);
                    var box=new TextBox{Multiline=true,AcceptsReturn=true,ScrollBars=ScrollBars.Vertical,
                        BackColor=Slate,ForeColor=Color.White,BorderStyle=BorderStyle.FixedSingle,Text=value};
                    box.SetBounds(0,79,566,chat?133:194);editor.Controls.Add(box);
                    int row=box.Bottom+10;
                    ButtonAt(editor,"清空",298,row,106).Click+=(s,e)=>box.Clear();
                    ButtonAt(editor,"恢复默认",416,row,150).Click+=(s,e)=>box.Text=defaults;
                    if(chat){
                        history.SetBounds(0,269,555,30);editor.Controls.Add(history);
                        Caption(editor,"开启后，翻译时会将最近 5 条已发送消息的原文一并发给翻译服务。",0,301,566,Muted);
                        Caption(editor,"记录仅保存在内存中。关闭并保存或退出程序后清空。",0,327,566,Muted);
                    }
                    open.Click+=(s,e)=>{page.Hide();editor.Show();hint.Text="";box.Focus();};
                    back.Click+=(s,e)=>{editor.Hide();page.Show();Page(currentPage);open.Focus();};
                    host.VisibleChanged+=(s,e)=>{if(!host.Visible){editor.Hide();page.Show();}};
                    return box;
                }
                var chatStyle=PreferenceEditor(t,true,options.ChatStyle,Options.DefaultChatStyle);
                var photoStyle=PreferenceEditor(photo,false,options.PhotoStyle,Options.DefaultPhotoStyle);
                Options Current()=>new Options{ChatStyle=chatStyle.Text,PhotoStyle=photoStyle.Text,DisableChatHistory=!history.Checked,OscPort=(int)port.Value,ChineseEngine=enginePick.SelectedIndex,Phrases=Array.ConvertAll(phraseFields,x=>x.Text),CopyPhrase=copyPhrase.Checked,Buttons=Array.ConvertAll(mappings,b=>PadMap.Id(b.SelectedIndex)),Url=url.Text.Trim(),Key=key.Text.Trim(),Chat=model.Text.Trim(),Target=CustomLanguage(target.Text),
                    AutoTranslate=automatic.Checked,AppendTranslation=!replaceText.Checked,GoogleSpeech=mode.SelectedIndex==3,GoogleLanguage=voiceTags[spokenLang.SelectedIndex],Temperature=temp.Value,VoiceUrl=audioUrl.Text.Trim(),VoiceKey=audioKey.Text.Trim(),Cloud=apiMode(),
                    ThirdParty=mode.SelectedIndex==2,VoiceKeyCode=(int)Combo(),VoiceTriggerMode=trigger.SelectedIndex,VoiceEndWaitSeconds=options.VoiceEndWaitSeconds,VoiceIdleSeconds=options.VoiceIdleSeconds,
                    Speech=speech.Text.Trim(),Typing=typing.Checked,MuteChatSound=!notify.Checked,ShareInput=!claim.Checked,Layout=LayoutIds[keyboard.SelectedIndex],
                    Vision=vision.SelectedIndex==1,VisionModel=visionModel.Text.Trim(),VisionUrl=visionUrl.Text.Trim(),VisionKey=visionKey.Text.Trim(),ScanLanguage=SourceTag(),ScanTarget=StandardTargets[destination.SelectedIndex]};
                testVoice.Click+=async(s,e)=>{
                    if(voiceTest!=null){voiceTest.Cancel();return;}
                    var o=Current();
                    if(!o.GoogleSpeech && (o.VoiceKey=="" || o.Speech=="")){voiceResult.Text="请填写语音模型名称和 API Key";return;}
                    try{if(!o.GoogleSpeech)o.Endpoint(true);}catch{voiceResult.Text="请检查语音 API 地址";return;}
                    using(var cancelTest=CancellationTokenSource.CreateLinkedTokenSource(token.Token)){
                        voiceTest=cancelTest;var ct=cancelTest.Token;
                        testVoice.Text="取消测试";asr.Enabled=speech.Enabled=audioUrl.Enabled=audioKey.Enabled=false;
                        var clips=new System.Collections.Generic.Queue<byte[]>();
                        bool uploading=false;
                        try{
                            using(var recorder=new Microphone()){
                                var clock=System.Diagnostics.Stopwatch.StartNew();
                                while(clock.ElapsedMilliseconds<3000){
                                    voiceResult.Text="请说话，剩余 "+(3-clock.ElapsedMilliseconds/1000)+" 秒";
                                    await Task.Delay(75,ct);ct.ThrowIfCancellationRequested();
                                    recorder.Read(clips,false);
                                }
                                recorder.Read(clips,true);
                            }
                            uploading=true;voiceResult.Text="正在识别…";
                            var report=await TestSpeech(o,clips,ct);
                            if(!f.IsDisposed && !ct.IsCancellationRequested)voiceResult.Text=report;
                        }catch(Exception err){
                            if(!f.IsDisposed)voiceResult.Text=ct.IsCancellationRequested?"测试已取消":uploading?CloudApi.Describe(err):"无法录音，请检查麦克风和系统权限";
                        }finally{
                            voiceTest=null;
                            if(!f.IsDisposed){
                                testVoice.Text="录音测试（3 秒）";asr.Enabled=speech.Enabled=audioUrl.Enabled=audioKey.Enabled=true;
                                if(ct.IsCancellationRequested)voiceResult.Text="测试已取消";
                            }
                        }
                    }
                };
                checkImage.Click+=async(s,e)=>{
                    var o=Current();
                    if(!o.ForVision().TranslationReady() || o.VisionModel==""){imageStatus.Text="请填写模型名称和 API Key";return;}
                    try{o.ForVision().Endpoint(false);}catch{imageStatus.Text="请检查 API 地址";return;}
                    checkImage.Enabled=false;imageStatus.Text="正在测试…";
                    try{
                        string report=await CloudApi.CheckImage(o,token.Token);
                        if(!f.IsDisposed)imageStatus.Text=report;
                    }catch(Exception ex){if(!f.IsDisposed)imageStatus.Text=CloudApi.Describe(ex);}
                    finally{if(!f.IsDisposed)checkImage.Enabled=true;}
                };
                string TestHint()=>Options.PublicIndex(url.Text)?"向哔哩哔哩发送一句测试问候语。":"发送一句问候语，可能产生 API 费用。";
                url.TextChanged+=(s,e)=>result.Text=TestHint();result.Text=TestHint();
                void CheckTranslationKey(){
                    if(!automatic.Checked || Options.PublicIndex(url.Text) || !string.IsNullOrWhiteSpace(key.Text))return;
                    automatic.Checked=false;
                    result.Text="请先填写翻译 API Key";
                    if(automatic.Focused)key.Focus();
                }
                automatic.CheckedChanged+=(s,e)=>{
                    result.Text=automatic.Checked?"发送时自动翻译，目标语言可在轮盘中选择。":TestHint();
                    CheckTranslationKey();
                };
                key.TextChanged+=(s,e)=>CheckTranslationKey();
                url.TextChanged+=(s,e)=>CheckTranslationKey();
                test.Click+=async(s,e)=>{
                    var o=Current();
                    o=o.ForTarget(SessionTarget(o));
                    if(!o.TranslationReady() || o.Chat==""){result.Text="请填写模型和密钥";return;}
                    try{o.Endpoint(false);}catch{result.Text="请检查 HTTPS 地址";return;}
                    test.Enabled=false;result.Text="正在测试…";
                    try{
                        var sample=o.Target.Contains("中") || o.Target.StartsWith("zh",StringComparison.OrdinalIgnoreCase)?"Hello":"你好";
                        string answer=await CloudApi.Run(o,sample,null,token.Token);
                        if(!f.IsDisposed)result.Text=string.IsNullOrWhiteSpace(answer)?"未收到译文":"成功  ·  "+answer.Trim();
                    }catch(Exception err){
                        if(!f.IsDisposed)result.Text=CloudApi.Describe(err);
                    }finally{if(!f.IsDisposed)test.Enabled=true;}
                };
                var cancel=ButtonAt(f,"取消",558,409,96);cancel.DialogResult=DialogResult.Cancel;
                var ok=ButtonAt(f,"保存",670,409,96);ok.BackColor=Teal;ok.ForeColor=Ink;
                void ModelHelp(string reason){
                    using(var dialog=new Form{Text="离线拼音 · 手动安装",Font=f.Font,BackColor=Ink,ForeColor=Color.White,
                        ClientSize=new Size(700,328),StartPosition=FormStartPosition.CenterParent,
                        FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false}){
                        Caption(dialog,reason,18,10,660,Color.White);
                        Caption(dialog,"下载 "+ModelStore.Name+"（约 366 MiB），在键盘页选择「本地导入」。",18,48,666,Color.White);
                        var urlBox=Field(dialog,"GitHub 原始下载地址（可复制）",ModelStore.Address,18,91,660);
                        var path=Field(dialog,"也可保留文件名放入下方目录，然后重新打开设置",ModelStore.Folder,18,165,660);
                        urlBox.ReadOnly=path.ReadOnly=true;
                        ButtonAt(dialog,"复制地址",18,269,132).Click+=(s,e)=>{urlBox.Focus();urlBox.SelectAll();try{urlBox.Copy();}catch{ }};
                        ButtonAt(dialog,"打开目录",168,269,132).Click+=(s,e)=>{
                            try{
                                Directory.CreateDirectory(ModelStore.Folder);
                                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ModelStore.Folder){UseShellExecute=true});
                            }catch{path.Focus();path.SelectAll();}
                        };
                        var close=ButtonAt(dialog,"关闭",565,269,113);close.DialogResult=DialogResult.OK;
                        dialog.CancelButton=close;dialog.ShowDialog(f);
                    }
                }
                bool stopped=false;
                async void InstallModel(string file){
                    if(transfer!=null){stopped=true;transfer.Cancel();return;}
                    stopped=false;
                    var source=CancellationTokenSource.CreateLinkedTokenSource(token.Token);
                    transfer=source;
                    source.CancelAfter(TimeSpan.FromMinutes(30));
                    ok.Enabled=enginePick.Enabled=import.Enabled=false;
                    download.Text="停止";
                    modelHint.Text=file==null?"正在连接下载站…":"正在校验模型…";
                    string failure=null;
                    var progress=new Progress<int>(n=>{
                        if(!f.IsDisposed && transfer==source)modelHint.Text=n<0?"国内节点不可用，正在尝试 GitHub…":(file==null?"下载并校验  ":"导入并校验  ")+n+"%";
                    });
                    try{
                        await Task.Run(()=>ModelStore.Fetch(file,progress,source.Token),source.Token);
                    }catch(Exception err){
                        failure=source.IsCancellationRequested?"操作已取消或超时。":
                            err is InvalidDataException?"模型校验失败，请检查文件版本。":
                            err is UnauthorizedAccessException?"无法写入本机模型目录。":
                            err is IOException?"读写失败，请检查空间和网络。":"下载失败，请重试或本地导入。";
                        Log("Model installation "+err.GetType().Name);
                    }finally{
                        transfer=null;source.Dispose();
                        if(!f.IsDisposed && !token.IsCancellationRequested){
                            ok.Enabled=enginePick.Enabled=import.Enabled=true;
                            download.Text="下载模型";EngineView();
                            if(failure!=null){modelHint.Text=failure;if(!stopped)ModelHelp(failure);}
                        }
                    }
                }
                download.Click+=(s,e)=>InstallModel(null);
                import.Click+=(s,e)=>{
                    using(var picker=new OpenFileDialog{Title="选择简体中文语言模型",Filter="语言模型 (*.gram)|*.gram",FileName=ModelStore.Name})
                        if(picker.ShowDialog(f)==DialogResult.OK)InstallModel(picker.FileName);
                };
                f.CancelButton=cancel;f.AcceptButton=ok;
                ok.Click+=(s,e)=>{
                    var o=Current();
                    if(o.ChineseEngine==FullEngine && ModelStore.Location()==null){
                        Page(0);EngineView();MessageBox.Show(f,"请先下载或导入完整语法模型。");return;
                    }
                    if(!PadMap.Valid(o.Buttons)){
                        Page(3);MessageBox.Show(f,"至少要有一个按键绑定为「返回 / 取消」。");return;
                    }
                    if(o.ThirdParty && !VoiceShortcut.Valid((Keys)o.VoiceKeyCode)){
                        Page(2);MessageBox.Show(f,"请选择第三方语音快捷键，例如 Shift + A 或 F2。");return;
                    }
                    if(Array.IndexOf(WheelLanguages,TargetName(target.Text))>=0){
                        Page(1);MessageBox.Show(f,"该语言已在轮盘中，请为第八格选择其他语言。");target.Focus();return;
                    }
                    if(o.AutoTranslate && !o.TranslationReady()){Page(1);MessageBox.Show(f,"自动翻译需要填写翻译 API Key");return;}
                    if(o.TranslationReady()){
                        try{o.Endpoint(false);}catch{Page(1);MessageBox.Show(f,"请检查翻译 HTTPS 地址");return;}
                        if(o.Chat==""){Page(1);MessageBox.Show(f,"请填写翻译模型");return;}
                    }
                    if(o.Vision && o.ForVision().TranslationReady()){
                        try{o.ForVision().Endpoint(false);}catch{Page(4);MessageBox.Show(f,"请检查拍照翻译 API 地址");return;}
                        if(o.VisionModel==""){Page(4);MessageBox.Show(f,"请填写视觉模型名称");return;}
                    }
                    if(o.Cloud && !o.GoogleSpeech){
                        try{if(!o.GoogleSpeech)o.Endpoint(true);}catch{Page(2);MessageBox.Show(f,"请检查语音 HTTPS 地址");return;}
                        if(o.Speech=="" || o.VoiceKey==""){Page(2);MessageBox.Show(f,"请填写语音模型和密钥");return;}
                    }
                    bool saved=true;
                    try{o.Save();}catch{
                        if(MessageBox.Show(f,"无法保存设置。仅本次使用？原配置不会改变。","设置",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
                        saved=false;
                    }
                    bool enableCapture=!o.ShareInput && (options.ShareInput || explicitlyEnabled || (!askedPriority && steam?.PriorityOff==true));
                    if(o.ChineseEngine!=currentEngine || !HasEngine)SelectEngine(o.ChineseEngine);
                    if(o.DisableChatHistory || o.Url!=options.Url || o.Key!=options.Key){
                        recentChat.Clear();translatedOriginal=null;
                    }
                    sessionLanguage=SessionTarget(o);options=o;
                    if(enableCapture && steam!=null){askedPriority=false;steam.CheckPriority();QueuePriorityPrompt();}
                    SetLayout(o.Layout);if(dash!=0)ResetDash();Tip(saved?"设置已保存":"设置仅本次生效");f.DialogResult=DialogResult.OK;
                };
                Page(0);
                if(testing){
                    f.Opacity=0;f.ShowInTaskbar=false;
                    f.Shown+=(s,e)=>{
                        FillSources(System.Threading.Tasks.Task.Run(OcrLanguages).GetAwaiter().GetResult());
                        Page(0);
                        if(!notify.Visible || notify.Left!=pages[0].Left+typing.Left || notify.Top!=pages[0].Top+claim.Bottom ||
                           !f.ClientRectangle.Contains(notify.Bounds) || notify.Checked==options.MuteChatSound)
                            throw new Exception("Chatbox sound setting");
                        foreach(var button in new[]{cancel,ok}){
                            // The invisible test form cannot reliably use native window hit testing.
                            if(!button.Visible || !f.ClientRectangle.Contains(button.Bounds) ||
                               f.Controls.Cast<Control>().Any(c=>c!=button && c.Visible && c.Bounds.IntersectsWith(button.Bounds)))
                                throw new Exception("Keyboard footer obscured");
                        }
                        notify.Checked=!notify.Checked;
                        if(Current().MuteChatSound==options.MuteChatSound)throw new Exception("Chatbox sound toggle");
                        notify.Checked=!notify.Checked;
                        decimal priorPort=port.Value;port.Value=9100;
                        if(Current().OscPort!=9100)throw new Exception("OSC settings");
                        port.Value=priorPort;
                        enginePick.SelectedIndex=FullEngine;
                        if(Current().ChineseEngine!=FullEngine || download.Visible!=(ModelStore.Location()==null))
                            throw new Exception("Full model selection");
                        using(var shot=new Bitmap(f.Width,f.Height)){
                            f.DrawToBitmap(shot,new Rectangle(0,0,f.Width,f.Height));
                            SnapshotImage(shot,"model.png");
                        }
                        enginePick.SelectedIndex=LightEngine;
                        if(Current().ChineseEngine!=LightEngine || download.Visible)throw new Exception("Light selection");
                        enginePick.SelectedIndex=CurrentEngine;
                        if(Current().ChineseEngine!=CurrentEngine || download.Visible || !testCurrent.Visible)throw new Exception("Current IME selection");
                        using(var shot=new Bitmap(f.Width,f.Height)){
                            f.DrawToBitmap(shot,new Rectangle(0,0,f.Width,f.Height));
                            SnapshotImage(shot,"current-ime.png");
                        }
                        enginePick.SelectedIndex=WindowsEngine;
                        if(Current().ChineseEngine!=WindowsEngine || import.Visible)throw new Exception("Windows selection");
                        for(int n=0;n<14;n++){
                            if(n==12){HelpPage(true);Page(5);}
                            if(n==6 || n==11)vision.SelectedIndex=n==11?1:0;
                            if(n==13)Page(6);
                            if(n<12)Page(n==11?4:n>=8?0:n>=5?n-2:Math.Min(n,2));
                            if(notify.Visible!=pages[0].Visible)throw new Exception("Chatbox sound page visibility");
                            if((n==6 || n==11) && (source.Visible!=(n==6) || visionModel.Visible!=(n==11) || Current().Vision!=(n==11)))
                                throw new Exception("Photo mode selection");
                            if(n>=8 && n<=10){
                                keyboard.SelectedIndex=n-8;
                                var frames=n==10?new[]{.4f,1.8f,3.7f,4.7f}:new[]{.3f,1.6f,3.7f,5.6f,2.6f,4.6f,6.6f};
                                for(int stage=0;stage<frames.Length;stage++){
                                    demo.TestTime=frames[stage];
                                    using(var tile=new Bitmap(demo.Width,demo.Height)){
                                        demo.DrawToBitmap(tile,new Rectangle(0,0,demo.Width,demo.Height));
                                        SnapshotImage(tile,"demo-"+(n-8)+"-"+stage+".png");
                                    }
                                }
                                demo.TestTime=3.7f;
                            }
                            if(n==1){
                                foreach(Control box in new Control[]{automatic,replaceText}){
                                    if(!box.Visible || !t.ClientRectangle.Contains(box.Bounds) || box.Top<test.Bottom ||
                                       t.GetChildAtPoint(new Point(box.Left+8,box.Top+15))!=box)
                                        throw new Exception("Translation checkbox obscured");
                                    foreach(Control other in t.Controls)
                                        if(other!=box && other.Visible && box.Bounds.IntersectsWith(other.Bounds))
                                            throw new Exception("Translation control overlap");
                                }
                                foreach(string fixedLanguage in WheelLanguages)
                                    if(target.Items.Contains(fixedLanguage))throw new Exception("Duplicate wheel option");
                                service.SelectedIndex=service.Items.Count-1;automatic.Checked=true;
                                if(key.Visible || !automatic.Checked || !Current().TranslationReady())throw new Exception("Free preset");
                                service.SelectedIndex=1;key.Text="  ";automatic.Checked=true;
                                if(automatic.Checked || !result.Text.Contains("API Key"))throw new Exception("Key required");
                                service.SelectedIndex=2;key.Text="test";automatic.Checked=true;
                                if(!Current().AutoTranslate)throw new Exception("Key present");
                                service.SelectedIndex=1;
                                if(key.Text!="test" || model.Text!="glm-4-flash")throw new Exception("GLM preset");
                                service.SelectedIndex=3;
                                if(automatic.Checked || key.Text!="" || url.Text!=ali)throw new Exception("Preset key cleared");
                                model.Text="my-model";
                                if(service.SelectedIndex!=0 || Current().Chat!="my-model")throw new Exception("Custom model");
                                service.SelectedIndex=2;
                                result.Text="发送一句问候语，可能产生 API 费用。";
                            }
                            if(n==11){
                                imagePreset.SelectedIndex=imagePreset.Items.Count-1;
                                if(visionKey.Visible || !Current().ForVision().TranslationReady())throw new Exception("Free vision");
                                imagePreset.SelectedIndex=1;
                                if(Current().VisionUrl!=Options.Zhipu || Current().VisionModel!="glm-4.6v-flash")throw new Exception("Vision preset");
                            }
                            if(n==3){
                                mode.SelectedIndex=3;
                                if(!Current().Cloud || !Current().GoogleSpeech || !google.Visible)throw new Exception("Google mode");
                                mode.SelectedIndex=1;asr.SelectedIndex=2;
                                if(Current().VoiceUrl!=silicon || Current().Speech!="FunAudioLLM/SenseVoiceSmall")throw new Exception("Speech preset");
                                if(trigger.Items.Count!=2 || shortcutHeading.Visible)throw new Exception("API voice mode and shortcut heading policy");}
                            if(n==4){
                                mode.SelectedIndex=2;if(trigger.Items.Count!=3)throw new Exception("Third-party voice mode policy");
                                trigger.SelectedIndex=1;shift.Checked=true;
                                mainKey.SelectedIndex=Array.IndexOf(VoiceShortcut.MainKeys,Keys.A);
                                if(Combo()!=(Keys.Shift|Keys.A) || !third.Visible || api.Visible || windows.Visible)
                                    throw new Exception("Voice settings");
                                if(!shortcutHeading.Visible || shortcutHeading.Text!="设置激活第三方语音输入法的快捷键" ||
                                   shortcutHeading.Bottom>mainKey.Top || shortcutHeading.Bottom>ctrl.Top ||
                                   TextRenderer.MeasureText(shortcutHeading.Text,shortcutHeading.Font).Width>shortcutHeading.Width ||
                                   voiceHelp[0].Text!="按住说话模式在语音输入期间会持续按住快捷键" ||
                                   voiceHelp[1].Text!="按下切换模式在语音开始和结束时各发送一次快捷键" ||
                                   voiceHelp[2].Text!="自动结束模式开启语音输入即发送一次快捷键" ||
                                   voiceHelp[2].Bottom>third.ClientSize.Height)
                                    throw new Exception("Third-party shortcut text and layout");
                                mode.SelectedIndex=0;
                                if(shortcutHeading.Visible)throw new Exception("Windows voice shortcut heading");
                                mode.SelectedIndex=2;
                            }
                            if(n==1 || n==11){
                                var box=n==1?chatStyle:photoStyle;
                                var editor=box.Parent;
                                var entry=f.Controls.OfType<Button>().Single(b=>b.Visible && b.Text=="翻译偏好");
                                if(entry.Top!=ok.Top || entry.Bounds.IntersectsWith(hint.Bounds))throw new Exception("Preference footer");
                                entry.PerformClick();
                                if(!box.Visible || !editor.ClientRectangle.Contains(box.Bounds))throw new Exception("Preference editor");
                                using(var shot=new Bitmap(f.Width,f.Height)){
                                    f.DrawToBitmap(shot,new Rectangle(0,0,f.Width,f.Height));
                                    SnapshotImage(shot,n==1?"preferences-chat.png":"preferences-photo.png");
                                }
                                string prior=box.Text;box.Clear();
                                if((n==1?Current().ChatStyle:Current().PhotoStyle)!="")throw new Exception("Clear preference");
                                box.Text=prior;editor.Controls.OfType<Button>().Single(b=>b.Text=="返回设置").PerformClick();
                            }
                            using(var bmp=new Bitmap(f.Width,f.Height)){
                                f.DrawToBitmap(bmp,new Rectangle(0,0,f.Width,f.Height));
                                SnapshotImage(bmp,"settings-"+n+".png");
                            }
                        }
                        f.Close();
                    };
                }
                EngineChanged+=EngineView;
                desktopSettings=f;
                try{if(Visible)f.ShowDialog(this);else f.ShowDialog();}
                finally{desktopSettings=null;settingsClosePending=settingsCloseQueued=false;EngineChanged-=EngineView;token.Cancel();}
            }
        }finally{configuring=false;blockButtons=steam!=null;lastActions=0;held=leftTrigger=false;}
    }
}
