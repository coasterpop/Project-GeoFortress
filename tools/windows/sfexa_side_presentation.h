// GPT6: original-aspect artwork inside an expanded host surface.
#pragma once
struct SfexaSidePresentation {
    float x,width,aspect;
};
inline SfexaSidePresentation sfexaSidePresentation(unsigned width,unsigned height,bool movie,bool boot) {
    if(width==684 && height==416) {
        if(movie || boot)return {86.f,512.f,4.f/3.f};
        return {0.f,684.f,16.f/9.f};
    }
    return {0.f,float(width),4.f/3.f};
}
