// Private pipe, no window, input injection or global keyboard state.
#include <windows.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.Data.Text.h>
#include <iostream>
#include <algorithm>
#include <string>
#include <vector>
using namespace winrt;
using namespace Windows::Data::Text;

using Words=std::vector<std::string>;
static Words convert(TextConversionGenerator& gen,std::string code){
    // Rime marks every syllable. Windows accepts unspaced pinyin. Preserve
    // boundaries before a/e/o so xi'an is not treated as xian.
    std::string spelling;
    for(size_t i=0;i<code.size();++i){
        if(code[i]!='\'' || (i+1<code.size() && strchr("aeo",code[i+1])))spelling+=code[i];
    }
    auto op=gen.GetCandidatesAsync(to_hstring(spelling),40);
    if(op.wait_for(std::chrono::milliseconds(1500))==Windows::Foundation::AsyncStatus::Started){
        op.Cancel();throw hresult_error(HRESULT_FROM_WIN32(ERROR_TIMEOUT));
    }
    Words words;
    for(auto const& item:op.GetResults()){
        // Never pass Latin echoes, punctuation or delimiters into the text buffer.
        if(item.empty() || std::any_of(item.begin(),item.end(),[](wchar_t ch){
            return !(ch==0x3007 || (ch>=0x3400 && ch<=0x9fff) || (ch>=0xd800 && ch<=0xdfff) || (ch>=0xf900 && ch<=0xfaff));
        }))continue;
        words.push_back(to_string(item));
    }
    return words;
}
int main(){
    try{
        init_apartment();
        TextConversionGenerator gen(L"zh-CN");
        if(gen.LanguageAvailableButNotInstalled() || convert(gen,"nihao").empty())return 3;
        std::cout<<"ready windows"<<std::endl;
        std::string input;
        while(std::getline(std::cin,input)){
            if(input.empty() || input.size()>512 || input.find_first_not_of("abcdefghijklmnopqrstuvwxyz'")!=std::string::npos)return 4;
            Words words;
            try{words=convert(gen,input);}
            catch(const hresult_invalid_argument&){if(input.find('\'')==std::string::npos)throw;}
            for(size_t i=0;i<words.size();++i)std::cout<<(i?"\t":"")<<words[i];
            std::cout<<std::endl;
        }
        return 0;
    }catch(const hresult_error& err){return static_cast<int>(err.code());}
    catch(...){return 5;}
}