using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Collections.Generic;

partial class PanelApp {
    Dictionary<string,Ellipse> markers=new Dictionary<string,Ellipse>();
    void DrawRobot() {
        var body=Get<Canvas>("Body");
        var armor=new LinearGradientBrush(C("#FFFFFF"),C("#B7CFEA"),25);
        var metal=new LinearGradientBrush(C("#567399"), C("#162A49"),55);
        var shadow=B("#CCDCF1");
        var edge=B("#7997BE");
        var white=Brushes.White;
        var blue=B("#246AEA");
        Action<Canvas,string,Brush,Brush> path=(parent,d,fill,line)=>{
            parent.Children.Add(new Path{Data=Geometry.Parse(d),Fill=fill,Stroke=line,StrokeThickness=1.15,StrokeLineJoin=PenLineJoin.Round});
        };
        path(body,"M75,357 A91,14 0 1 0 257,357 A91,14 0 1 0 75,357",null,shadow);
        path(body,"M91,356 A75,9 0 1 0 241,356 A75,9 0 1 0 91,356",B("#D3E2F6"),null);
        path(body,"M151,49 H181 V79 H151Z M143,131 H189 V190 H143Z",metal,edge);
        path(body,"M130,76 L151,64 H181 L202,76 L205,101 L190,146 L180,153 H152 L142,146 L127,101 Z",armor,edge);
        path(body,"M134,81 L153,70 H179 L198,81 L193,107 L183,118 H149 L139,107 Z",white,shadow);
        path(body,"M143,77 L153,72 H179 L189,77 L183,84 H149Z",metal,null);
        path(body,"M149,127 L154,131 H178 L183,127 M150,137 L155,141 H177 L182,137 M149,160 H183 M149,169 H183",null,edge);
        path(body,"M139,176 H193 L201,193 L181,217 H151 L131,193 Z",metal,edge);
        path(body,"M142,176 H190 L194,186 L179,204 H153 L138,186Z",armor,edge);
        path(body,"M150,183 H182 L176,190 H156 Z",blue,null);
        for(int i=0;i<2;i++) {
            Canvas side=new Canvas();
            if(i==1) side.RenderTransform=new MatrixTransform(-1,0,0,1,332,0);
            body.Children.Add(side);
            path(side,"M129,79 L111,81 L98,140 L90,194 L101,198 L117,145 L135,94Z",metal,edge);
            path(side,"M132,78 Q113,61 104,86 L101,101 L125,109 L135,96Z",armor,edge);
            path(side,"M109,86 Q113,73 126,80 L120,94 L106,96Z",white,null);
            path(side,"M103,100 L126,106 L125,111 L102,105Z",blue,null);
            path(side,"M106,109 L124,115 L117,138 L100,134Z",armor,edge);
            path(side,"M99,134 Q86,143 98,155 L110,154 L116,144 L111,137Z",metal,edge);
            path(side,"M94,151 L112,155 L112,169 L101,199 L85,195 L87,167Z",armor,edge);
            path(side,"M95,156 L103,158 L92,187 L89,184Z",white,null);
            path(side,"M86,197 L100,201 L99,209 L83,206Z M84,207 L99,211 L102,225 L99,229 L95,221 L94,235 L90,236 L90,221 L87,235 L83,232 L84,218 L81,230 L78,227 L79,215Z",metal,edge);
            path(side,"M127,201 Q131,194 155,205 L152,264 L147,332 L121,331 L125,266Z",metal,edge);
            path(side,"M128,199 L157,212 L155,241 L148,254 L124,251 L120,216Z",armor,edge);
            path(side,"M126,208 L135,212 L131,243 L126,240Z",white,null);
            path(side,"M125,202 L132,199 L135,204 L126,216Z",blue,null);
            path(side,"M124,254 L149,256 L151,270 L145,278 L124,276 L119,263Z",metal,edge);
            path(side,"M125,258 L143,260 L141,269 L127,268Z",B("#7088AA"),null);
            path(side,"M121,274 L150,279 L151,297 L144,330 L121,327 L116,292Z",armor,edge);
            path(side,"M123,280 L133,283 L128,320 L123,312Z",white,null);
            path(side,"M118,290 L124,292 L126,311 L120,307Z",blue,null);
            path(side,"M119,328 L145,332 L145,350 H114Z",metal,edge);
            path(side,"M119,337 H143 L148,353 L145,358 L104,356 L105,349Z",armor,edge);
            path(side,"M104,353 L148,354 L146,360 L104,358Z",metal,null);
        }
        path(body,"M143,30 Q144,13 166,13 Q188,13 189,30 L187,50 L179,60 H153 L145,50Z",armor,edge);
        path(body,"M146,31 Q166,24 186,31 L184,44 L176,50 H156 L148,44Z",metal,null);
        path(body,"M154,37 L162,38 M170,38 L178,37",null,B("#67E6FF"));
        path(body,"M159,55 H173 M158,64 H174",null,edge);
        Mark(body,"depth","头部相机",166,35,false,21);
        Mark(body,"host","主控",166,100,true,70);
        Mark(body,"ra","右臂",110,120,false,103);
        Mark(body,"la","左臂",222,120,true,123);
        Mark(body,"battery","电池",166,143,false,156);
        Mark(body,"waist","腰部",166,178,true,155);
        Mark(body,"rightCam","右腕相机",93,201,false,189);
        Mark(body,"leftCam","左腕相机",239,201,true,189);
        Mark(body,"rightHand","右灵巧手",90,223,false,226);
        Mark(body,"leftHand","左灵巧手",242,223,true,226);
        Mark(body,"rl","右腿",135,266,false,282);
        Mark(body,"ll","左腿",197,266,true,282);
    }
    void Mark(Canvas body,string key,string label,int x,int y,bool right,int top) {
        bool camera=IsCamera(key)||IsHand(key);
        int end=right?265:67;
        body.Children.Add(new Polyline{Points=new PointCollection{new Point(x,y), new Point(right?245:87,y),new Point(end,top+13)},Stroke=B("#8DA7CB"),StrokeThickness=1.2});
        var dot=new Ellipse{Width=12,Height=12,Stroke=Brushes.White,StrokeThickness=2};
        markers[key]=dot;
        Canvas.SetLeft(dot,x-6);Canvas.SetTop(dot,y-6);body.Children.Add(dot);
        var b=new Button{Content=label,FontSize=13,Foreground=B(camera?"#155FD7":"#334E73"),Background=B(camera?"#E1EEFF":"#F4F8FF"),FontWeight=camera?FontWeights.Bold:FontWeights.Normal,Padding=new Thickness(0),Height=26,Width=camera?65:53,ToolTip="查看"+label+"状态"};
        b.Click+=(s,e)=>SelectPart(key);
        Canvas.SetLeft(b,right?265:camera?2:14);Canvas.SetTop(b,top);body.Children.Add(b);
    }
}
