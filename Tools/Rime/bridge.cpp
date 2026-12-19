// A private session per input worker. UTF-8 lines over anonymous pipes only.
#define RIME_IMPORTS
#include <rime_api.h>
#include <filesystem>
#include <string>
#include <iostream>
#include <algorithm>
namespace fs = std::filesystem;

int wmain(int argc, wchar_t **argv) {
    const bool deploy = argc==2 && std::wstring(argv[1])==L"--build";
    const bool light = argc==2 && std::wstring(argv[1])==L"--light";
    const auto root = fs::current_path();
    const auto models = light ? root/"build" : argc==3 && std::wstring(argv[1])==L"--model-dir" ? fs::path(argv[2]) : root;
    const std::string prebuilt=(root/"build").u8string();
#ifdef SPARROW_COMPARE_LIGHT
    auto user = fs::temp_directory_path() / "SparrowCompare-Light";
#else
    auto user = deploy ? root : fs::temp_directory_path() / (light?"SparrowChat-Light":"VRPinyin-Rime");
#endif
    fs::create_directories(user);
    std::string shared=models.u8string(), local=user.u8string();
    RimeApi *api=rime_get_api();
    RIME_STRUCT(RimeTraits,t);
    t.shared_data_dir=shared.c_str();
    t.user_data_dir=local.c_str();
    if(models!=root)t.prebuilt_data_dir=prebuilt.c_str();
    t.app_name="rime.vrpinyin";
    t.min_log_level=deploy ? 1 : 2;
    t.log_dir="";
    api->setup(&t);
    if(deploy){
        api->deployer_initialize(&t);
        return api->deploy()?0:2;
    }
    if(!fs::exists(root/"build"/"wanxiang.table.bin"))return 3;
#ifndef SPARROW_COMPARE_LIGHT
    auto gram=models/"wanxiang-lts-zh-hans.gram";
    if(!light){
        if(!fs::exists(gram))return 3;
        auto bytes=fs::file_size(gram);
        if(bytes!=383928364 && bytes!=383924268)return 3;
    }
#endif
    api->initialize(&t);
    if(!api->find_module("octagram"))return 4;
    auto id=api->create_session();
    if(!id || !api->select_schema(id,light?"vrwl":"vrwx"))return 5;
    std::cout<<(light?"ready light ":"ready ")<<api->get_version()<<std::endl;
    std::string input;
    while(std::getline(std::cin,input)){
        api->clear_composition(id);
        if(input.size()<=512 && input.find_first_not_of("abcdefghijklmnopqrstuvwxyz'")==std::string::npos
           && api->set_input(id,input.c_str())){
            RimeCandidateListIterator it{};
            if(api->candidate_list_begin(id,&it)){
                const int limit=input.find('\'')==std::string::npos?160:40;
                for(int n=0;n<limit && api->candidate_list_next(&it);++n){
                    if(n)std::cout<<'\t';
                    std::cout<<it.candidate.text;
                }
                api->candidate_list_end(&it);
            }
        }
        std::cout<<std::endl;
    }
    api->destroy_session(id);
    api->finalize();
    return 0;
}
