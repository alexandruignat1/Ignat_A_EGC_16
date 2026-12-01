#version 330 core

// TEMA, varianta A: un ceas analogic desenat in intregime aici, pe un singur dreptunghi (Quad).
// C# trimite doar unghiurile acelor, tema (zi / noapte) si cativa parametri; tot desenul se face
// pentru fiecare pixel, din distante. In afara cadranului pixelul e complet transparent (alfa 0).
//
// Toate formele sunt date ca "distanta cu semn" (sd): negativa in interiorul formei, pozitiva in afara.
// Asa marginea neteda se face la fel pentru toate: smoothstep pe o latime de un pixel (fwidth).

in vec3 vColor;
in vec2 vUV;

uniform bool uShowUV;

// unghiurile acelor, in grade, masurate de la ora 12 in sensul acelor de ceasornic (calculate in C#)
uniform float uHourAngle;
uniform float uMinuteAngle;
uniform float uSecondAngle;

uniform float uNight;        // 0 = tema de zi, 1 = tema de noapte (Tween in C#, tasta Space)
uniform vec3 uDayFace;       // fundalul cadranului ziua
uniform vec3 uNightFace;     // fundalul cadranului noaptea
uniform vec3 uDayInk;        // culoarea gradatiilor si a acelor ziua
uniform vec3 uNightInk;      // aceeasi, noaptea (luminoasa)
uniform vec3 uAccent;        // culoarea secundarului

uniform float uRimWidth;     // grosimea ramei (Param)
uniform float uHandWidth;    // grosimea minutarului; orarul si secundarul se scaleaza dupa el (Param)
uniform int uShowMoon;       // 0 / 1: fereastra cu faza lunii (Param int)
uniform float uMoonPhase;    // faza lunii: 0 = luna noua, 0.5 = luna plina

out vec4 FragColor;

const float PI = 3.14159265;
const float R = 0.48;        // raza cadranului, in coordonate centrate (panoul merge de la -0.5 la 0.5)

// Cat "acopera" forma pixelul curent: 1 in interior, 0 in afara, o trecere de ~1 pixel pe margine.
float fill(float sd)
{
    float w = fwidth(sd);
    return 1.0 - smoothstep(-w, w, sd);
}

// Distanta de la p la segmentul ab (Inigo Quilez, 2D distance functions).
float sdSegment(vec2 p, vec2 a, vec2 b)
{
    vec2 pa = p - a, ba = b - a;
    float h = clamp(dot(pa, ba) / dot(ba, ba), 0.0, 1.0);
    return length(pa - ba * h);
}

// Distanta cu semn la un dreptunghi centrat in origine, cu semilaturile b.
float sdBox(vec2 p, vec2 b)
{
    vec2 d = abs(p) - b;
    return length(max(d, 0.0)) + min(max(d.x, d.y), 0.0);
}

// Directia unui unghi dat in grade, masurat de la ora 12 in sensul acelor (x = sin, y = cos).
vec2 clockDir(float degrees)
{
    float a = radians(degrees);
    return vec2(sin(a), cos(a));
}

// Un ac: un segment de la centru (cu o mica "coada" in spate) pana la lungimea data, cu capetele rotunjite.
float sdHand(vec2 p, float degrees, float len, float tail, float halfWidth)
{
    vec2 d = clockDir(degrees);
    return sdSegment(p, -d * tail, d * len) - halfWidth;
}

void main()
{
    if (uShowUV)
    {
        FragColor = vec4(vUV, 0.0, 1.0);
        return;
    }

    // Coordonate centrate: (0, 0) in mijlocul panoului, y in sus.
    vec2 p = vUV - 0.5;
    float r = length(p);

    // Culorile temei curente: amestec intre zi si noapte dupa uNight (care trece lin de la 0 la 1).
    vec3 face = mix(uDayFace, uNightFace, uNight);
    vec3 ink = mix(uDayInk, uNightInk, uNight);

    // --- Cadranul: un pic mai inchis spre margine, ca sa nu para plat ----------------------
    vec3 color = face * (1.0 - 0.25 * smoothstep(0.1, R, r));

    // --- Fereastra cu faza lunii (bonus) --------------------------------------------------
    if (uShowMoon != 0)
    {
        vec2 mc = vec2(0.0, -0.19);      // centrul ferestrei, deasupra orei 6
        float mr = 0.075;                // raza ferestrei
        vec2 q = p - mc;

        // fereastra: un disc albastru-inchis cu o margine subtire
        float window = fill(length(q) - mr);
        float windowRim = fill(abs(length(q) - mr) - 0.004);
        vec3 sky = vec3(0.05, 0.07, 0.15);

        // luna: un disc ceva mai mic; partea luminata e la dreapta terminatorului (luna in crestere)
        // sau la stanga lui (luna in descrestere). Terminatorul e o elipsa: x = cos(2 pi faza) * sqrt(1 - y^2).
        float lr = mr * 0.72;
        vec2 m = q / lr;                                     // coordonate normalizate pe discul lunii
        float moonDisc = fill(length(q) - lr);
        float xt = cos(2.0 * PI * uMoonPhase) * sqrt(max(1.0 - m.y * m.y, 0.0));
        float s = uMoonPhase < 0.5 ? m.x : -m.x;
        float lit = smoothstep(-0.04, 0.04, s - xt);

        vec3 moon = mix(vec3(0.16, 0.17, 0.22), vec3(0.95, 0.93, 0.82), lit);
        vec3 windowColor = mix(sky, moon, moonDisc);

        color = mix(color, windowColor, window);
        color = mix(color, ink * 0.8, windowRim);
    }

    // --- Cele 60 de gradatii -----------------------------------------------------------------
    // Unghiul punctului, de la ora 12, in sensul acelor; il transform in "a cata gradatie" e cea mai apropiata.
    float angle = atan(p.x, p.y);                        // intre -pi si pi
    float k = floor(angle / (2.0 * PI) * 60.0 + 0.5);    // indicele gradatiei celei mai apropiate
    // gradatia k are directia d; trec punctul in sistemul ei: y de-a lungul gradatiei, x perpendicular
    vec2 d = clockDir(k * 6.0);
    vec2 local = vec2(dot(p, vec2(d.y, -d.x)), dot(p, d));

    bool isHour = mod(k, 5.0) == 0.0;                  // la fiecare 5 minute e o ora
    float outer = R - uRimWidth - 0.012;               // gradatiile incep putin inauntrul ramei
    float tickLen = isHour ? 0.065 : 0.028;
    float tickHalfW = isHour ? 0.0085 : 0.003;
    float sdTick = sdBox(local - vec2(0.0, outer - tickLen * 0.5), vec2(tickHalfW, tickLen * 0.5));
    color = mix(color, ink, fill(sdTick));

    // --- Acele: noaptea au o mica "stralucire" in jurul lor (vopsea fosforescenta) ------------------
    float hw = uHandWidth;
    float sdHour = sdHand(p, uHourAngle, 0.22, 0.04, hw * 1.7);
    float sdMinute = sdHand(p, uMinuteAngle, 0.34, 0.05, hw);
    float sdSecond = sdHand(p, uSecondAngle, 0.38, 0.09, hw * 0.4);

    // umbra acelor, putin deplasata in jos si la dreapta, doar ziua
    vec2 shadowOffset = vec2(0.006, -0.008);
    float sdShadow = min(sdHand(p - shadowOffset, uHourAngle, 0.22, 0.04, hw * 1.7),
                         sdHand(p - shadowOffset, uMinuteAngle, 0.34, 0.05, hw));
    color = mix(color, color * 0.75, (1.0 - uNight) * fill(sdShadow - 0.004) * 0.8);

    // stralucirea de noapte: scade exponential cu distanta pana la ace
    float glow = exp(-max(min(sdHour, sdMinute), 0.0) * 60.0);
    color += uNightInk * glow * 0.25 * uNight;

    color = mix(color, ink, fill(sdHour));
    color = mix(color, ink, fill(sdMinute));
    color = mix(color, uAccent, fill(sdSecond));

    // capacul din centru (peste ace) si un punct mic in mijlocul lui
    color = mix(color, uAccent, fill(r - hw * 2.4));
    color = mix(color, face, fill(r - hw * 0.8));

    // --- Rama: un inel intre R - uRimWidth si R, cu un mic degrade "metalic" ------------------------
    float sdRim = abs(r - (R - uRimWidth * 0.5)) - uRimWidth * 0.5;
    float shine = 0.5 + 0.5 * dot(normalize(p + 1e-5), normalize(vec2(-1.0, 1.0)));  // mai deschis sus-stanga
    vec3 rimColor = mix(ink * 0.6, mix(ink, vec3(1.0), 0.35), shine);
    color = mix(color, rimColor, fill(sdRim));

    // --- In afara cadranului: transparent, cu marginea neteda ----------------------------------------
    float alpha = fill(r - R);
    FragColor = vec4(color * vColor, alpha);
}
