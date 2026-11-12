#include <libchdr/chd.h>
#include <cstdio>
#include <vector>
#include <algorithm>
#include <stdexcept>
#include <cstring>
#include <string>
#include <io.h>
#include <fcntl.h>
#include <share.h>
#include <sys/stat.h>

struct DiscLayout {
    unsigned int stride=2048, offset=0;
    unsigned long long sectors=0, bytes=0;
    bool framed=false, mode2=false;
};

static DiscLayout layout(chd_file* chd,const chd_header* h) {
    DiscLayout result;
    if(!h->logicalbytes || !h->hunkbytes || h->hunkbytes>16*1024*1024)
        throw std::runtime_error("Invalid CHD logical or hunk size.");
    if(h->unitbytes==2448 || h->unitbytes==2352) {
        char metadata[1024]={};
        uint32_t length=0;
        uint32_t tag=CDROM_TRACK_METADATA2_TAG;
        chd_error error=chd_get_metadata(chd,tag,0,metadata,sizeof(metadata)-1,&length,nullptr,nullptr);
        bool extended=error==CHDERR_NONE;
        if(!extended) {
            tag=CDROM_TRACK_METADATA_TAG;
            error=chd_get_metadata(chd,tag,0,metadata,sizeof(metadata)-1,&length,nullptr,nullptr);
        }
        if(error!=CHDERR_NONE || length>=sizeof(metadata))
            throw std::runtime_error("Raw-sector CHD is missing supported track metadata.");
        int track=0,frames=0,pregap=0,postgap=0;
        char type[64]={},subtype[64]={},pgtype[64]={},pgsub[64]={};
        int fields=extended
            ?sscanf(metadata,"TRACK:%d TYPE:%63s SUBTYPE:%63s FRAMES:%d PREGAP:%d PGTYPE:%63s PGSUB:%63s POSTGAP:%d",&track,type,subtype,&frames,&pregap,pgtype,pgsub,&postgap)
            :sscanf(metadata,"TRACK:%d TYPE:%63s SUBTYPE:%63s FRAMES:%d",&track,type,subtype,&frames);
        if(fields!=(extended?8:4) || track!=1 || frames<=0 || pregap!=0 || postgap!=0)
            throw std::runtime_error("CHD track layout is unsupported: one data track without gaps is required.");
        for(uint32_t otherTag:{(uint32_t)CDROM_TRACK_METADATA_TAG,(uint32_t)CDROM_TRACK_METADATA2_TAG}) {
            if(chd_get_metadata(chd,otherTag,1,metadata,sizeof(metadata)-1,nullptr,nullptr,nullptr)==CHDERR_NONE)
                throw std::runtime_error("Multitrack/audio CHDs are unsupported for this game.");
        }
        if(strcmp(type,"MODE1")==0 || strcmp(type,"MODE2_FORM1")==0) result.offset=0;
        else if(strcmp(type,"MODE1_RAW")==0) result.offset=16;
        else if(strcmp(type,"MODE2_RAW")==0) {result.offset=24;result.mode2=true;}
        else throw std::runtime_error(std::string("Unsupported CHD data track type: ")+type);
        result.stride=h->unitbytes;
        result.framed=true;
        result.sectors=(unsigned long long)frames;
        if(h->hunkbytes%result.stride || h->logicalbytes%result.stride || result.sectors>h->logicalbytes/result.stride)
            throw std::runtime_error("CHD data track exceeds available sectors or crosses hunk boundaries.");
        result.bytes=result.sectors*2048;
    } else {
        // Older/generic CHDs can label a contiguous DVD byte stream with 512-byte units.
        if((h->unitbytes!=2048 && h->unitbytes!=512 && h->unitbytes!=1) || h->logicalbytes%2048)
            throw std::runtime_error("Unsupported CHD sector layout: unit="+std::to_string(h->unitbytes)+", hunk="+std::to_string(h->hunkbytes)+", logical="+std::to_string(h->logicalbytes)+". Please report these values.");
        result.bytes=h->logicalbytes;
        result.sectors=result.bytes/2048;
    }
    return result;
}

int wmain(int argc, wchar_t** argv) {
    FILE* input=nullptr; FILE* output=nullptr; chd_file* chd=nullptr;
    bool created=false;
    bool info=argc==3 && wcscmp(argv[1],L"--info")==0;
    try {
        if(argc!=3) throw std::runtime_error("Usage: GeoChdTool input.chd output.disc, or --info input.chd");
        input=_wfopen(argv[info?2:1],L"rb");
        if(!input) throw std::runtime_error("Cannot open the CHD backup for reading.");
        chd_error error=chd_open_file(input,CHD_OPEN_READ,nullptr,&chd);
        if(error!=CHDERR_NONE) throw std::runtime_error(chd_error_string(error));
        const chd_header* h=chd_get_header(chd);
        DiscLayout disc=layout(chd,h);
        if(info) { printf("BYTES=%llu\nUNIT=%u\nHUNK=%u\nFRAMED=%d\n",disc.bytes,h->unitbytes,h->hunkbytes,(int)disc.framed); chd_close(chd); fclose(input); return 0; }
        int fd=-1;
        if(_wsopen_s(&fd,argv[2],_O_CREAT|_O_EXCL|_O_WRONLY|_O_BINARY,_SH_DENYWR,_S_IREAD|_S_IWRITE)!=0)
            throw std::runtime_error("Cannot create temporary disc file; existing files are never overwritten.");
        created=true;
        output=_fdopen(fd,"wb");
        if(!output) { _close(fd); throw std::runtime_error("Cannot open temporary output stream."); }
        std::vector<unsigned char> buffer(h->hunkbytes);
        unsigned long long done=0,written=0; int last=-1;
        for(unsigned int index=0;done<h->logicalbytes;++index) {
            error=chd_read(chd,index,buffer.data());
            if(error!=CHDERR_NONE) throw std::runtime_error(chd_error_string(error));
            size_t count=(size_t)std::min<unsigned long long>(buffer.size(),h->logicalbytes-done);
            if(disc.framed) {
                for(size_t pos=0;pos<count && written<disc.bytes;pos+=disc.stride) {
                    if(disc.offset) {
                        const unsigned char* sector=buffer.data()+pos;
                        if(sector[0]!=0 || sector[11]!=0 || sector[15]!=(disc.mode2?2:1))
                            throw std::runtime_error("Invalid raw CD sector header.");
                        for(int n=1;n<11;++n) if(sector[n]!=255) throw std::runtime_error("Invalid raw CD sector sync.");
                        if(disc.mode2 && (sector[18]&0x20)) throw std::runtime_error("Mode 2 Form 2 sectors cannot contain this game's DVD filesystem.");
                    }
                    if(fwrite(buffer.data()+pos+disc.offset,1,2048,output)!=2048)
                        throw std::runtime_error("Cannot write temporary disc data. Check free disk space.");
                    written+=2048;
                }
            } else {
                if(fwrite(buffer.data(),1,count,output)!=count) throw std::runtime_error("Cannot write temporary disc data. Check free disk space.");
                written+=count;
            }
            done+=count;
            int percent=(int)(done*100/h->logicalbytes);
            if(percent!=last) { printf("PROGRESS %d\n",percent); fflush(stdout); last=percent; }
        }
        if(written!=disc.bytes) throw std::runtime_error("Truncated decoded CHD data.");
        int result=fclose(output); output=nullptr;
        if(result) throw std::runtime_error("Cannot finish writing temporary disc data.");
        chd_close(chd); fclose(input); return 0;
    } catch(const std::exception& e) {
        fprintf(stderr,"%s\n",e.what());
        if(output) fclose(output);
        if(chd) chd_close(chd);
        if(input) fclose(input);
        if(created) _wremove(argv[2]);
        return 1;
    }
}
