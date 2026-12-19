#define NOMINMAX
#include <windows.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.Globalization.h>
#include <winrt/Windows.Graphics.Imaging.h>
#include <winrt/Windows.Media.Ocr.h>
#include <winrt/Windows.Storage.Streams.h>
#include <string>
using namespace winrt;
using namespace Windows::Media::Ocr;
using namespace Windows::Graphics::Imaging;
using namespace Windows::Storage::Streams;
struct Apartment {
    Apartment(){init_apartment(apartment_type::multi_threaded);}
    ~Apartment(){uninit_apartment();}
};
extern "C" __declspec(dllexport) int __cdecl Recognize(const wchar_t* tag,const uint8_t* data,int width,int height,wchar_t* output,int capacity){
    try{
        Apartment init;
        std::wstring text;
        if(!data){
            for(auto const& lang:OcrEngine::AvailableRecognizerLanguages()){
                if(!text.empty())text+=L"|";
                text+=lang.LanguageTag().c_str();
            }
        }else{
            if(width<1 || height<1 || width>4096 || height>4096)return E_INVALIDARG;
            auto engine=OcrEngine::TryCreateFromLanguage(Windows::Globalization::Language(tag));
            if(!engine)return HRESULT_FROM_WIN32(ERROR_NOT_FOUND);
            DataWriter bytes;
            bytes.WriteBytes(array_view<const uint8_t>(data,data+width*height*4));
            auto bmp=SoftwareBitmap::CreateCopyFromBuffer(bytes.DetachBuffer(),BitmapPixelFormat::Bgra8,width,height,BitmapAlphaMode::Ignore);
            auto result=engine.RecognizeAsync(bmp).get();
            for(auto const& line:result.Lines()){
                if(!text.empty())text+=L"\n";
                text+=line.Text().c_str();
            }
            bmp.Close();
        }
        if(text.size()>=size_t(capacity))return HRESULT_FROM_WIN32(ERROR_INSUFFICIENT_BUFFER);
        wcscpy_s(output,capacity,text.c_str());
        return 0;
    }catch(...){return to_hresult();}
}
