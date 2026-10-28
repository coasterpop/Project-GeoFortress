// GPT6: retain every native row/column when fitting the image to its output aspect.
#pragma once
#include <algorithm>
#include <cmath>
struct SfexaPresentMinimum { int width, height; };
inline SfexaPresentMinimum sfexaPresentMinimum(float width,float height,float aspect) {
    if(aspect<=0.0f) aspect=width/height;
    return {int(std::ceil(std::max(width,height*aspect))),
            int(std::ceil(std::max(height,width/aspect)))};
}
