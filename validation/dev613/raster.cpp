#include <cmath>
#include <algorithm>
using namespace std;
extern "C" void draw(int N,float* v,int* idx,int count,unsigned char* tex,int w,int h,float* depth,unsigned char* out,int bark){
 for(int t=0;t<count;t+=3){
 float *a=v+8*idx[t],*b=v+8*idx[t+1],*c=v+8*idx[t+2];
 float x=b[0]-a[0],y=b[1]-a[1],u=c[0]-a[0],q=c[1]-a[1],det=x*q-y*u;
 if(abs(det)<1e-6)continue;
 for(int j=max(0,int(min({a[1],b[1],c[1]})));j<=min(N-1,int(max({a[1],b[1],c[1]})));j++)
 for(int i=max(0,int(min({a[0],b[0],c[0]})));i<=min(N-1,int(max({a[0],b[0],c[0]})));i++){
 float X=i+.5-a[0],Y=j+.5-a[1],s=(X*q-Y*u)/det,r=(x*Y-y*X)/det;
 if(s<0||r<0||s+r>1)continue;
 auto f=[&](int k){return a[k]*(1-r-s)+b[k]*s+c[k]*r;};
 int p=i+j*N;if(f(2)<depth[p])continue;
 auto src=tex+4*((int(floor(f(3)*w))%w+w)%w+w*((int(floor(f(4)*h))%h+h)%h));
 if(!bark&&src[3]<107)continue;
 depth[p]=f(2);out[4*p+3]=255;
 for(int k=0;k<3;k++){
 float rgb=pow(src[k]/255.f,2.2f)*(.22+.78*f(5+k));
 if(!bark)rgb=min(rgb*(k==0?.78:k==1?.92:.65),k==0?.14:k==1?.25:.09);
 out[4*p+k]=255*pow(max(rgb,0.f),1/2.2);
 }
 }
 }
}
