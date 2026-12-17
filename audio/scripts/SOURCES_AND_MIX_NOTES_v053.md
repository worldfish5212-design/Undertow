# K-99B  /  Combat and loss  ·  v0.0.53

Six mono audition masters for Undertow. All direct audio and all convolution kernels come from the local recordings. No generated tones, pitch sweeps, noise beds, synthetic sub layers or synthesized reverbs were mixed in. The three user masters and the previous versions are listening and measurement references only.

## Reproduction

From the Undertow root in PowerShell, use the supplied environment. The optional survey prints source duration, near-full-scale sample count, six band percentages and ranked onset candidates in milliseconds with their local peak dBFS. The default build makes two independent renders. Verification rebuilds in memory and checks the six files and reports without writing.

~~~powershell
$py = 'python'
$script = 'audio\k99b_audition\codex63_combat_v053\build_realistic_combat_v053.py'
& $py $script --inspect
& $py $script
& $py $script --verify
~~~

## Edit and measurement conventions

- The pre-edit pass ranked 4 ms and 38 ms energy against the preceding 50 ms, then measured local peak, spectral centroid and the full-take spectrum. The short attack edits were refined at sample resolution. The rifle slate, sync beep near 14.79 s on 675850 and overloaded glass break near 16.83 s on 610933 were excluded. Each used source window must remain below 0.999 full scale in every channel.
- Mono fold-down precedes Kaiser polyphase resampling. Rate is relative to real time. In and out are seconds on the local 48 kHz WAV clock, rounded to six decimals with the out-point exclusive. Duration, attack, release and exponential time constant are on the output clock. The attack and release use cubic smoothstep. Gain is the layer peak before exponential attenuation. HP and LP are the third-order Butterworth bandpass edges in Hz.
- The IR row gives the recorded decay, with the output position used as predelay. The impulse responses use the recorded tails to suggest the space. No measured ship response was available. Partial spectral whitening uses 75 Hz Gaussian power smoothing. A second-order bandpass at the IR edges feeds linear convolution. The wet level is relative to dry RMS.
- Mastering uses a fourth-order Butterworth bandpass, peak-normalized tanh with the stated drive, then a second-order cleanup at 0.78 times the lower and 1.22 times the upper edge, capped at 21 kHz. The opening ramp is five samples. The final 490 ms for death or 320 ms for combat taper to a silent last millisecond. A weighted mean correction precedes normalization to -1.25 dBFS. Seed 990053 distributes integer rounding residuals by one count to give a zero PCM sum.
- Source percentages sum the separate dry layer energies before summing or mastering. They are a reproducible proxy, not perceptual percentages. All six use recorded sources exclusively. The manifest labels the water bubbles, steam, boiler and compressed air as public domain without a government attribution. They are counted separately. The NASA pad recording is classified by its manifest title and description.
- The tonal test checks for a fixed 4 Hz bin holding at least 25% of power across seven consecutive 250 ms Hann windows, with 50 ms hops above -50 dBFS. It screens for a dominant steady tone. Provenance and the signal path establish what generated the audio. Band ratios use one-sided power over the full file. LUFS is integrated BS.1770 via pyloudnorm.

## Keel failure  /  `boss_death_tear.wav`

The first split opens into three overlapping buckles. Slowed latch chatter moves against a lower groan. The last plate lets go into two differently pitched water fronts and a close gurgle.

27 layers from 20 files including the IR. Convolution return -12.8 dB. Master passband 29–13700 Hz with 0.74 drive.

Dry energy by source rights  ·  CC0 98.66%  ·  Other PD 1.34%

| Part | At s | Source | In s | Out s | Rate | Dur s | HP–LP Hz | Gain | Attack ms | Release ms | Decay s |
|---|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| dry | 0 | 812592 | 0.000500 | 0.139958 | 0.56 | 0.249 | 310–10500 | 0.83 | 0.146 | 90.000 | 0.095 |
| dry | 0 | 340598 | 0.469000 | 1.011917 | 0.61 | 0.89 | 90–11600 | 0.96 | 0.229 | 250.000 | – |
| dry | 0 | 335976 | 0.000000 | 1.015208 | 0.47 | 2.16 | 42–3300 | 1.23 | 0.167 | 640.000 | 1.14 |
| dry | 0.006 | 487143 | 20.856000 | 21.208813 | 0.49 | 0.72 | 76–6800 | 0.57 | 2.000 | 180.000 | – |
| dry | 0.012 | 675793 | 1.154000 | 2.195917 | 0.69 | 1.51 | 35–2600 | 0.78 | 9.000 | 660.000 | 0.53 |
| dry | 0.028 | 218888 | 1.034000 | 1.626812 | 0.52 | 1.14 | 30–1150 | 0.85 | 0.542 | 310.000 | – |
| dry | 0.115 | 451708 | 1.267000 | 1.874604 | 0.31 | 1.96 | 132–4550 | 0.53 | 36.000 | 540.000 | – |
| dry | 0.294 | 878048 | 2.690000 | 3.526500 | 0.35 | 2.39 | 89–850 | 0.139 | 290.000 | 720.000 | – |
| dry | 0.579 | 675850 | 15.845000 | 16.511917 | 0.57 | 1.17 | 85–4900 | 0.41 | 9.000 | 440.000 | 0.68 |
| dry | 0.734 | 703248 | 0.170000 | 0.901417 | 0.46 | 1.59 | 48–5100 | 0.59 | 8.000 | 580.000 | 0.83 |
| dry | 0.77 | 675793 | 14.871000 | 15.613500 | 0.55 | 1.35 | 31–870 | 0.67 | 12.000 | 570.000 | 1 |
| dry | 1.017 | 429130 | 0.672000 | 1.034708 | 0.39 | 0.93 | 106–2900 | 0.2 | 21.000 | 310.000 | – |
| dry | 1.306 | 487143 | 8.000000 | 8.642417 | 0.44 | 1.46 | 68–4700 | 0.68 | 18.000 | 530.000 | 0.76 |
| dry | 1.373 | 406197 | 0.318000 | 1.673208 | 0.56 | 2.42 | 29–2350 | 0.79 | 3.000 | 680.000 | – |
| dry | 1.485 | 483166 | 1.860000 | 2.042708 | 0.29 | 0.63 | 169–1420 | 0.067 | 85.000 | 230.000 | – |
| dry | 1.759 | 451708 | 18.430000 | 19.081208 | 0.37 | 1.76 | 148–3200 | 0.35 | 65.000 | 540.000 | – |
| dry | 1.925 | 760050 | 12.930000 | 14.249292 | 0.46 | 2.868 | 95–5400 | 0.45 | 930.000 | 980.000 | – |
| dry | 2.03 | 453383 | 20.020000 | 20.570417 | 0.43 | 1.28 | 520–8100 | 0.215 | 5.000 | 340.000 | – |
| dry | 2.186 | 675256 | 4.746000 | 5.342708 | 0.51 | 1.17 | 40–3200 | 0.71 | 22.000 | 310.000 | 0.72 |
| dry | 2.524 | 675850 | 0.683000 | 1.191000 | 0.4 | 1.27 | 102–4650 | 0.52 | 66.000 | 590.000 | – |
| dry | 2.701 | 340598 | 2.775000 | 3.518604 | 0.44 | 1.69 | 59–4700 | 0.74 | 0.542 | 310.000 | – |
| dry | 2.738 | 703247 | 0.112000 | 1.179000 | 0.55 | 1.94 | 36–6100 | 0.75 | 12.000 | 630.000 | – |
| dry | 2.78 | 523022 | 3.390000 | 4.756125 | 0.68 | 2.009 | 135–10900 | 0.57 | 360.000 | 840.000 | – |
| dry | 2.811 | 675793 | 2.008000 | 3.200813 | 0.71 | 1.68 | 31–1400 | 0.8 | 19.000 | 570.000 | 0.64 |
| dry | 2.969 | 178734 | 3.497000 | 4.941813 | 0.86 | 1.68 | 450–12000 | 0.32 | 153.000 | 930.000 | – |
| dry | 3.043 | bubbles | 16.998000 | 19.224542 | 1.29 | 1.726 | 78–1640 | 0.34 | 190.000 | 890.000 | – |
| dry | 3.418 | 487143 | 20.861000 | 21.348500 | 0.39 | 1.25 | 92–1810 | 0.21 | 12.000 | 670.000 | – |
| IR | 0.027 | 406197 | 0.656000 | 1.650500 | 0.65 | 1.53 | 70–4900 | 1 | 2.000 | 397.792 | – |

## Magazine cook-off  /  `boss_death_cookoff.wav`

Seven main fronts at 0.050, 0.763, 1.347, 2.129, 2.823, 3.418 and 3.929 s. Short, enclosed reports give way to exposed exhaust. The largest report breaks out into two rolling thunder perspectives.

40 layers from 17 files including the IR. Convolution return -15 dB. Master passband 27–14200 Hz with 0.92 drive.

Dry energy by source rights  ·  CC0 94.36%  ·  NASA PD 5.18%  ·  Other PD 0.46%

| Part | At s | Source | In s | Out s | Rate | Dur s | HP–LP Hz | Gain | Attack ms | Release ms | Decay s |
|---|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| dry | 0 | 453383 | 20.029000 | 20.439417 | 0.72 | 0.57 | 330–7200 | 0.19 | 6.000 | 250.000 | – |
| dry | 0.047 | 406197 | 0.323000 | 1.123417 | 0.69 | 1.16 | 44–2300 | 0.68 | 1.000 | 430.000 | 0.49 |
| dry | 0.05 | 438534 | 2.120000 | 2.712000 | 0.74 | 0.8 | 39–2900 | 0.9 | 1.000 | 390.000 | 0.51 |
| dry | 0.054 | 486037 | 21.467000 | 21.936812 | 0.81 | 0.58 | 91–5300 | 0.46 | 0.292 | 220.000 | 0.27 |
| dry | 0.069 | 675793 | 1.151000 | 1.606417 | 0.66 | 0.69 | 33–1320 | 0.59 | 8.000 | 310.000 | 0.43 |
| dry | 0.236 | 703248 | 0.149000 | 0.912604 | 0.83 | 0.92 | 190–7300 | 0.27 | 3.000 | 320.000 | – |
| dry | 0.42 | Artemis | 13.920000 | 16.915208 | 0.78 | 3.84 | 105–5900 | 0.51 | 510.000 | 470.000 | – |
| dry | 0.734 | Boiler | 1.977000 | 2.887812 | 0.69 | 1.32 | 540–8400 | 0.245 | 91.000 | 490.000 | – |
| dry | 0.763 | 486037 | 7.040000 | 7.684000 | 0.7 | 0.92 | 44–4200 | 0.84 | 1.000 | 380.000 | 0.4 |
| dry | 0.771 | 340598 | 2.776000 | 3.432500 | 0.65 | 1.01 | 80–4200 | 0.53 | 0.542 | 310.000 | – |
| dry | 0.782 | 685417 | 2.990000 | 3.515000 | 1.25 | 0.42 | 42–180 | 0.23 | 21.000 | 230.000 | 0.25 |
| dry | 0.985 | 438534 | 20.832000 | 21.176104 | 0.93 | 0.37 | 73–2600 | 0.32 | 3.000 | 190.000 | 0.19 |
| dry | 1.347 | 438534 | 7.020000 | 7.526313 | 0.61 | 0.83 | 34–2900 | 0.85 | 2.000 | 350.000 | 0.44 |
| dry | 1.348 | 336009 | 0.020542 | 0.457354 | 0.78 | 0.56 | 94–9400 | 0.83 | 0.083 | 220.000 | – |
| dry | 1.354 | 675793 | 14.886000 | 15.542000 | 0.82 | 0.8 | 40–1450 | 0.63 | 10.000 | 290.000 | 0.42 |
| dry | 1.39 | Steam_engine | 32.400000 | 32.656667 | 0.59 | 0.435 | 750–9800 | 0.25 | 9.000 | 220.000 | – |
| dry | 1.52 | 703247 | 0.144000 | 1.034417 | 0.84 | 1.06 | 137–6650 | 0.45 | 2.000 | 410.000 | – |
| dry | 1.78 | 453383 | 21.926000 | 22.478500 | 0.65 | 0.85 | 460–9900 | 0.24 | 10.000 | 310.000 | – |
| dry | 2.129 | 486037 | 13.698000 | 14.369500 | 0.79 | 0.85 | 53–7100 | 0.74 | 0.417 | 370.000 | 0.36 |
| dry | 2.142 | 218888 | 1.033000 | 1.527000 | 0.65 | 0.76 | 38–1600 | 0.71 | 0.542 | 310.000 | – |
| dry | 2.171 | 438534 | 15.160000 | 15.707812 | 0.83 | 0.66 | 63–2800 | 0.47 | 1.000 | 350.000 | 0.38 |
| dry | 2.183 | Steam_engine | 35.898000 | 36.473104 | 0.71 | 0.81 | 650–9100 | 0.235 | 27.000 | 410.000 | – |
| dry | 2.466 | 340598 | 0.466000 | 1.005417 | 0.87 | 0.62 | 157–6050 | 0.35 | 0.542 | 260.396 | – |
| dry | 2.823 | 438534 | 8.856000 | 9.372813 | 0.76 | 0.68 | 35–2500 | 0.72 | 1.000 | 310.000 | 0.43 |
| dry | 2.832 | 486037 | 1.779000 | 2.214000 | 0.87 | 0.5 | 88–7500 | 0.58 | 0.333 | 270.000 | 0.29 |
| dry | 2.847 | 675793 | 2.018000 | 2.336000 | 0.6 | 0.53 | 32–1280 | 0.52 | 5.000 | 230.000 | 0.39 |
| dry | 2.911 | Artemis | 18.310000 | 20.228417 | 1.09 | 1.76 | 225–8800 | 0.4 | 220.000 | 720.000 | – |
| dry | 3.09 | 703248 | 0.484000 | 0.975417 | 0.63 | 0.78 | 75–6900 | 0.32 | 0.542 | 310.000 | – |
| dry | 3.412 | 406197 | 0.557000 | 1.114604 | 0.82 | 0.68 | 76–4600 | 0.47 | 6.000 | 260.000 | 0.37 |
| dry | 3.418 | 438534 | 19.432000 | 19.883208 | 0.94 | 0.48 | 63–3400 | 0.58 | 2.000 | 240.000 | 0.27 |
| dry | 3.49 | 486037 | 15.203000 | 15.595000 | 1.12 | 0.35 | 118–7900 | 0.37 | 0.292 | 170.000 | 0.19 |
| dry | 3.929 | 336009 | 0.020542 | 0.740354 | 0.59 | 1.22 | 68–11800 | 1.24 | 0.083 | 560.000 | – |
| dry | 3.93 | 438534 | 24.925000 | 25.599479 | 0.54 | 1.249 | 31–3900 | 1.04 | 2.000 | 530.000 | 0.68 |
| dry | 3.943 | 486037 | 8.761000 | 9.560500 | 0.65 | 1.23 | 45–6800 | 0.91 | 3.000 | 570.000 | 0.54 |
| dry | 3.947 | 869468 | 0.009000 | 0.297312 | 0.93 | 0.31 | 36–220 | 0.18 | 13.000 | 210.000 | 0.25 |
| dry | 3.958 | 675793 | 1.157000 | 1.847208 | 0.58 | 1.19 | 34–1420 | 0.85 | 16.000 | 550.000 | 0.56 |
| dry | 3.973 | 458015 | 0.872000 | 1.713812 | 0.69 | 1.22 | 46–3260 | 0.68 | 24.000 | 390.000 | 0.91 |
| dry | 4.047 | 703247 | 0.254000 | 1.109000 | 0.75 | 1.14 | 118–7800 | 0.41 | 14.000 | 460.000 | 0.59 |
| dry | 4.104 | 505113 | 1.654000 | 2.385687 | 0.68 | 1.076 | 76–2900 | 0.47 | 50.000 | 470.000 | 0.93 |
| dry | 4.34 | 340598 | 3.632000 | 4.167271 | 0.66 | 0.811 | 142–6400 | 0.24 | 3.000 | 380.000 | – |
| IR | 0.033 | 406197 | 0.704000 | 1.635500 | 0.81 | 1.15 | 112–4500 | 1 | 2.000 | 299.000 | – |

## Pressure collapse  /  `boss_death_implosion.wav`

Ice, a tiny glass fracture and a binding latch give way to the pile strike. A short, band-limited depth impact sits inside it. Two softer water returns at 0.947 and 1.634 s lose their upper edge before the ocean closes in.

29 layers from 16 files including the IR. Convolution return -11.9 dB. Master passband 23–2580 Hz with 1.14 drive.

Dry energy by source rights  ·  CC0 84.12%  ·  NOAA PD 13.65%  ·  Other PD 2.23%

| Part | At s | Source | In s | Out s | Rate | Dur s | HP–LP Hz | Gain | Attack ms | Release ms | Decay s |
|---|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| dry | 0 | 610933 | 15.936604 | 16.007021 | 0.32 | 0.22 | 180–3700 | 0.47 | 0.250 | 78.000 | – |
| dry | 0.004 | Ice-Calv | 17.979000 | 18.249604 | 0.66 | 0.41 | 57–2200 | 0.41 | 3.000 | 160.000 | – |
| dry | 0.036 | 451708 | 10.802000 | 10.864729 | 0.28 | 0.224 | 108–1640 | 0.43 | 14.000 | 91.000 | – |
| dry | 0.048 | 878048 | 1.497000 | 1.575208 | 0.34 | 0.23 | 98–760 | 0.072 | 49.000 | 56.000 | – |
| dry | 0.092 | 340598 | 0.470000 | 0.545000 | 0.46 | 0.163 | 193–2040 | 0.32 | 1.000 | 71.000 | 0.14 |
| dry | 0.121 | 610933 | 15.287000 | 15.349354 | 0.43 | 0.145 | 390–2600 | 0.33 | 1.000 | 60.000 | – |
| dry | 0.248 | Pile | 1.041000 | 1.578208 | 0.68 | 0.79 | 70–2630 | 1.17 | 1.000 | 320.000 | 0.36 |
| dry | 0.257 | 877023 | 0.000000 | 1.393208 | 1.08 | 1.29 | 32–1550 | 1.08 | 0.312 | 470.000 | 0.72 |
| dry | 0.258 | 147879 | 0.000000 | 0.475604 | 1.16 | 0.41 | 29–176 | 0.59 | 0.792 | 210.000 | 0.201 |
| dry | 0.263 | 406197 | 0.321000 | 1.130208 | 0.68 | 1.19 | 38–780 | 0.86 | 2.000 | 480.000 | 0.38 |
| dry | 0.269 | 159402 | 0.226000 | 1.553500 | 0.75 | 1.77 | 78–525 | 0.74 | 6.000 | 560.000 | 0.51 |
| dry | 0.276 | 675793 | 1.151000 | 1.688604 | 0.56 | 0.96 | 43–594 | 0.71 | 15.000 | 480.000 | 0.4 |
| dry | 0.278 | Quake | 14.560000 | 17.223229 | 3.73 | 0.714 | 24–123 | 0.46 | 31.000 | 290.000 | 0.35 |
| dry | 0.303 | Ice-Calv | 23.966000 | 25.048313 | 0.79 | 1.37 | 86–1340 | 0.46 | 54.000 | 440.000 | 0.56 |
| dry | 0.31 | bubbles | 25.390000 | 30.608208 | 1.17 | 4.46 | 83–1570 | 0.33 | 190.000 | 1410.000 | 1.92 |
| dry | 0.332 | 519008 | 0.012000 | 0.815000 | 0.55 | 1.46 | 131–1440 | 0.26 | 17.000 | 670.000 | 0.5 |
| dry | 0.681 | Quiet-AWI | 2.210000 | 5.318417 | 0.76 | 4.09 | 49–1100 | 0.108 | 260.000 | 1520.000 | 2.15 |
| dry | 0.947 | 324924 | 0.388000 | 0.993208 | 0.89 | 0.68 | 31–558 | 0.73 | 4.000 | 310.000 | 0.29 |
| dry | 0.948 | Pile | 5.043000 | 5.350812 | 0.57 | 0.54 | 64–890 | 0.53 | 3.000 | 270.000 | 0.28 |
| dry | 0.965 | 147879 | 0.131000 | 0.641604 | 1.38 | 0.37 | 32–159 | 0.33 | 11.000 | 220.000 | 0.21 |
| dry | 0.969 | Quake | 15.820000 | 17.556000 | 3.1 | 0.56 | 24–111 | 0.24 | 26.000 | 240.000 | 0.29 |
| dry | 1.012 | 877023 | 0.427000 | 1.289417 | 0.77 | 1.12 | 47–490 | 0.32 | 39.000 | 540.000 | 0.66 |
| dry | 1.438 | Ice-Calv | 21.595000 | 23.965708 | 0.71 | 3.339 | 45–690 | 0.218 | 170.000 | 1270.000 | 1.54 |
| dry | 1.634 | 147879 | 0.002000 | 0.475000 | 0.86 | 0.55 | 25–149 | 0.25 | 12.000 | 270.000 | 0.24 |
| dry | 1.639 | 324924 | 0.390000 | 1.028500 | 0.694 | 0.92 | 29–402 | 0.49 | 9.000 | 430.000 | 0.44 |
| dry | 1.655 | Ice-Calv | 11.422000 | 12.319000 | 0.65 | 1.38 | 50–690 | 0.365 | 18.000 | 540.000 | 0.56 |
| dry | 1.68 | Quake | 26.030000 | 28.396417 | 3.48 | 0.68 | 27–109 | 0.18 | 29.000 | 280.000 | 0.36 |
| dry | 1.773 | 877023 | 0.728000 | 3.174896 | 0.82 | 2.984 | 52–568 | 0.169 | 140.000 | 1130.000 | 1.39 |
| dry | 2.265 | bubbles | 8.040000 | 10.318500 | 0.93 | 2.45 | 121–1230 | 0.09 | 180.000 | 1080.000 | 1.38 |
| IR | 0.043 | Ice-Calv | 18.220000 | 19.637500 | 0.75 | 1.89 | 46–1040 | 1 | 2.000 | 491.396 | – |

## Armor penetration  /  `railgun_ap_penetrate.wav`

A tight crack and a tearing plate share the first few milliseconds. Two darker interior hits at 0.122 and 0.279 s lead into a receding vapor jet and loose metal inside the hull.

22 layers from 18 files including the IR. Convolution return -11.4 dB. Master passband 33–16900 Hz with 0.91 drive.

Dry energy by source rights  ·  CC0 99.94%  ·  Other PD 0.06%

| Part | At s | Source | In s | Out s | Rate | Dur s | HP–LP Hz | Gain | Attack ms | Release ms | Decay s |
|---|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| dry | 0 | 336009 | 0.020542 | 0.586000 | 0.93 | 0.608 | 73–15900 | 1.51 | 0.062 | 290.000 | – |
| dry | 0 | 438510 | 13.816000 | 14.223688 | 1.27 | 0.321 | 360–13500 | 0.53 | 0.208 | 140.000 | 0.122 |
| dry | 0 | 721072 | 0.823000 | 2.140208 | 0.89 | 1.48 | 43–6300 | 0.89 | 0.271 | 610.000 | 0.364 |
| dry | 0.00035 | 812592 | 0.000896 | 0.141667 | 0.68 | 0.207 | 185–14000 | 0.91 | 0.104 | 76.000 | 0.103 |
| dry | 0.0013 | 675951 | 1.621000 | 1.964250 | 0.51 | 0.673 | 270–8100 | 0.48 | 0.271 | 310.000 | 0.174 |
| dry | 0.003 | 218888 | 1.036000 | 1.729771 | 0.77 | 0.901 | 44–4300 | 1.12 | 0.625 | 340.000 | 0.41 |
| dry | 0.006 | 487143 | 16.641000 | 17.159167 | 0.68 | 0.762 | 115–7700 | 0.67 | 4.000 | 340.000 | 0.265 |
| dry | 0.011 | 340598 | 2.778000 | 3.474979 | 0.72 | 0.968 | 102–6500 | 0.77 | 0.479 | 340.000 | 0.32 |
| dry | 0.039 | 675850 | 15.846000 | 16.431396 | 0.79 | 0.741 | 347–7900 | 0.35 | 4.000 | 290.000 | 0.33 |
| dry | 0.104 | 582631 | 0.123000 | 0.237563 | 1.45 | 0.079 | 1570–11600 | 0.167 | 1.000 | 41.000 | – |
| dry | 0.122 | 406197 | 0.322000 | 1.724333 | 0.73 | 1.921 | 41–2600 | 1.12 | 1.000 | 630.000 | 0.52 |
| dry | 0.126 | 675793 | 1.157000 | 1.562000 | 0.75 | 0.54 | 36–1900 | 0.77 | 4.000 | 240.000 | 0.25 |
| dry | 0.146 | Can_of | 6.615000 | 7.203812 | 1.28 | 0.46 | 820–9100 | 0.24 | 6.000 | 180.000 | 0.24 |
| dry | 0.147 | 675256 | 4.751000 | 5.232917 | 0.79 | 0.61 | 86–5600 | 0.56 | 8.000 | 270.000 | 0.33 |
| dry | 0.163 | 750166 | 0.411000 | 0.775333 | 0.48 | 0.759 | 480–8700 | 0.287 | 11.000 | 370.000 | 0.367 |
| dry | 0.279 | 335976 | 0.000000 | 1.123208 | 0.54 | 2.08 | 41–2310 | 0.89 | 0.375 | 720.000 | 0.88 |
| dry | 0.284 | 675793 | 14.879000 | 15.281604 | 0.66 | 0.61 | 34–1040 | 0.64 | 12.000 | 280.000 | 0.31 |
| dry | 0.298 | 487143 | 20.859000 | 21.268500 | 0.65 | 0.63 | 155–3900 | 0.42 | 14.000 | 290.000 | 0.31 |
| dry | 0.385 | 703247 | 0.408000 | 1.664646 | 0.68 | 1.848 | 122–5550 | 0.407 | 24.000 | 580.000 | 0.723 |
| dry | 0.508 | 812592 | 0.155000 | 0.507812 | 0.63 | 0.56 | 230–6400 | 0.224 | 2.000 | 260.000 | – |
| dry | 0.764 | 453383 | 20.035000 | 21.032937 | 0.66 | 1.512 | 430–8800 | 0.163 | 13.000 | 610.000 | 0.57 |
| dry | 1.132 | 340598 | 3.632000 | 4.458896 | 0.68 | 1.216 | 125–5650 | 0.112 | 3.000 | 500.000 | – |
| IR | 0.017 | 406197 | 0.639000 | 1.618208 | 0.72 | 1.36 | 91–5600 | 1 | 2.000 | 353.604 | – |

## Open-air burst  /  `railgun_flak_airburst.wav`

A close snap outruns the body of the report. Brief, offset pieces of flyby tape disperse into an outdoor thunder tail. The only convolution here comes from distant thunder.

21 layers from 11 files including the IR. Convolution return -18.3 dB. Master passband 55–17700 Hz with 1.56 drive.

Dry energy by source rights  ·  CC0 100.00%

| Part | At s | Source | In s | Out s | Rate | Dur s | HP–LP Hz | Gain | Attack ms | Release ms | Decay s |
|---|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| dry | 0 | 336009 | 0.020563 | 0.549562 | 1.15 | 0.46 | 78–16700 | 2.16 | 0.062 | 220.000 | 0.154 |
| dry | 0 | 721072 | 0.823417 | 1.539104 | 1.12 | 0.639 | 60–9200 | 1.09 | 0.250 | 290.000 | 0.194 |
| dry | 0 | 486037 | 21.468000 | 22.161000 | 1.26 | 0.55 | 89–14400 | 0.98 | 0.083 | 230.000 | 0.147 |
| dry | 0.001 | 486037 | 13.699000 | 14.387021 | 1.07 | 0.643 | 91–11200 | 0.73 | 0.396 | 340.000 | 0.191 |
| dry | 0.004 | 438510 | 9.790000 | 10.166000 | 1.51 | 0.249 | 260–14100 | 0.58 | 0.375 | 120.000 | 0.095 |
| dry | 0.008 | 438534 | 2.122000 | 2.645125 | 1.04 | 0.503 | 69–3600 | 0.76 | 1.000 | 250.000 | 0.201 |
| dry | 0.021 | 675953 | 11.037000 | 11.132229 | 1.38 | 0.069 | 1120–13500 | 0.249 | 0.417 | 43.000 | – |
| dry | 0.032 | 438858 | 14.307000 | 14.898646 | 1.23 | 0.481 | 260–8900 | 0.425 | 8.000 | 230.000 | 0.24 |
| dry | 0.048 | 675600 | 0.018000 | 0.141250 | 1.56 | 0.079 | 880–14700 | 0.245 | 1.000 | 43.000 | – |
| dry | 0.071 | 438510 | 17.593000 | 17.971563 | 1.12 | 0.338 | 580–9900 | 0.304 | 2.000 | 220.000 | 0.18 |
| dry | 0.095 | 675953 | 1.645000 | 1.736813 | 1.02 | 0.09 | 1220–11300 | 0.16 | 2.000 | 74.000 | – |
| dry | 0.132 | 675600 | 0.721000 | 0.833667 | 1.31 | 0.086 | 1070–12300 | 0.159 | 4.000 | 48.000 | – |
| dry | 0.156 | 534023 | 2.286000 | 4.259000 | 0.97 | 2.034 | 75–4450 | 0.55 | 100.000 | 530.000 | 0.87 |
| dry | 0.16 | 438858 | 4.911000 | 5.433354 | 0.91 | 0.574 | 437–7800 | 0.305 | 11.000 | 330.000 | 0.273 |
| dry | 0.179 | 675953 | 12.710000 | 12.818646 | 1.53 | 0.071 | 820–12800 | 0.132 | 2.000 | 60.000 | – |
| dry | 0.211 | 675600 | 1.719000 | 1.923708 | 0.89 | 0.23 | 750–7900 | 0.089 | 23.000 | 130.000 | – |
| dry | 0.269 | 505113 | 1.887000 | 3.959521 | 1.08 | 1.919 | 93–3850 | 0.55 | 66.000 | 500.000 | 0.96 |
| dry | 0.287 | 438510 | 13.938000 | 14.399167 | 1.22 | 0.378 | 590–8600 | 0.155 | 35.000 | 180.000 | 0.214 |
| dry | 0.36 | 675953 | 5.725000 | 5.890896 | 1.16 | 0.143 | 970–10900 | 0.071 | 6.000 | 82.000 | – |
| dry | 0.429 | 675600 | 1.809000 | 2.237812 | 1.28 | 0.335 | 640–7500 | 0.096 | 23.000 | 180.000 | – |
| dry | 0.456 | 458015 | 1.451000 | 2.845833 | 0.81 | 1.722 | 80–2370 | 0.31 | 116.000 | 510.000 | 0.93 |
| IR | 0.072 | 505113 | 2.820000 | 3.792167 | 1.12 | 0.868 | 121–3590 | 1 | 2.000 | 225.688 | – |

## Fragment strikes  /  `railgun_flak_shred.wav`

Twenty-three individual punctures in uneven clusters cross a heavier three-layer spar break. A pressure release briefly masks the last hits, leaving a small metal rattle behind.

32 layers from 15 files including the IR. Convolution return -16.8 dB. Master passband 68–17400 Hz with 0.83 drive.

Dry energy by source rights  ·  CC0 99.89%  ·  Other PD 0.11%

| Part | At s | Source | In s | Out s | Rate | Dur s | HP–LP Hz | Gain | Attack ms | Release ms | Decay s |
|---|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| hit | 0 | 675951 | 1.621312 | 1.804917 | 1.08 | 0.17 | 480–14200 | 0.89 | 0.125 | 79.896 | 0.061200000000000004 |
| hit | 0.002 | 812592 | 0.000771 | 0.138813 | 1.19 | 0.116 | 195–15800 | 0.92 | 0.417 | 54.521 | 0.06612 |
| hit | 0.014 | 438510 | 17.593000 | 17.767854 | 1.24 | 0.141 | 106–10300 | 0.76 | 0.417 | 66.271 | 0.08036999999999998 |
| hit | 0.037 | 675951 | 8.447604 | 8.586208 | 1.32 | 0.105 | 570–15100 | 0.54 | 0.417 | 49.354 | 0.0378 |
| hit | 0.049 | 675600 | 0.019000 | 0.131500 | 1.52 | 0.074 | 1120–14100 | 0.39 | 0.417 | 34.771 | 0.026639999999999997 |
| hit | 0.081 | 675256 | 4.758000 | 5.009604 | 1.36 | 0.185 | 172–9200 | 0.74 | 0.417 | 86.958 | 0.10544999999999999 |
| hit | 0.092 | 675951 | 21.761000 | 21.927542 | 0.91 | 0.183 | 410–11300 | 0.64 | 0.417 | 86.000 | 0.06588 |
| hit | 0.133 | 675951 | 5.348000 | 5.490604 | 1.55 | 0.092 | 610–15800 | 0.47 | 0.417 | 43.250 | 0.03312 |
| hit | 0.153 | 592388 | 0.006000 | 0.200687 | 1.24 | 0.157 | 330–16400 | 0.63 | 0.417 | 73.792 | 0.08948999999999999 |
| hit | 0.159 | 675953 | 12.709708 | 12.847333 | 1.39 | 0.099 | 860–13900 | 0.37 | 0.417 | 46.521 | 0.03564 |
| hit | 0.178 | 675951 | 12.881104 | 13.008646 | 1.17 | 0.109 | 617–16100 | 0.51 | 0.417 | 51.229 | 0.03924 |
| dry | 0.222 | 218888 | 1.033000 | 1.684208 | 0.88 | 0.74 | 70–4700 | 1.19 | 1.000 | 370.000 | 0.35 |
| hit | 0.233 | 438510 | 9.790208 | 9.962438 | 1.09 | 0.158 | 119–9100 | 0.81 | 0.417 | 74.250 | 0.09005999999999999 |
| hit | 0.241 | 675951 | 2.841208 | 3.016313 | 0.85 | 0.206 | 390–11400 | 0.62 | 0.417 | 96.812 | 0.07415999999999999 |
| dry | 0.268 | 675850 | 15.846000 | 16.245958 | 0.95 | 0.421 | 201–9600 | 0.47 | 3.000 | 190.000 | 0.24 |
| hit | 0.272 | 675256 | 6.956000 | 7.190062 | 0.94 | 0.249 | 132–8900 | 0.85 | 0.417 | 117.021 | 0.14193 |
| hit | 0.313 | 675951 | 17.025896 | 17.163646 | 1.45 | 0.095 | 610–14300 | 0.45 | 0.417 | 44.646 | 0.0342 |
| hit | 0.328 | 812592 | 0.154000 | 0.420646 | 0.88 | 0.303 | 217–12800 | 0.66 | 0.417 | 142.417 | 0.17270999999999997 |
| dry | 0.343 | 592388 | 0.290000 | 0.880500 | 0.81 | 0.729 | 269–13900 | 0.41 | 17.000 | 320.000 | 0.308 |
| dry | 0.364 | 750166 | 0.409000 | 1.283271 | 0.54 | 1.619 | 547–9700 | 0.361 | 21.000 | 612.000 | 1.27 |
| hit | 0.371 | 675951 | 25.686208 | 25.853083 | 1.62 | 0.103 | 760–15000 | 0.51 | 0.417 | 48.417 | 0.037079999999999995 |
| hit | 0.392 | 675600 | 0.928000 | 1.031750 | 1.14 | 0.091 | 710–12800 | 0.336 | 0.417 | 42.771 | 0.03276 |
| dry | 0.408 | Air_duster_short | 1.047000 | 1.444604 | 0.71 | 0.56 | 1220–14300 | 0.187 | 2.000 | 290.000 | 0.33 |
| hit | 0.456 | 675951 | 11.066604 | 11.213500 | 1.02 | 0.144 | 432–12200 | 0.58 | 0.417 | 67.688 | 0.05184 |
| hit | 0.469 | 592388 | 0.848000 | 1.101271 | 1.34 | 0.189 | 270–16100 | 0.51 | 0.417 | 88.833 | 0.10772999999999999 |
| hit | 0.507 | 675951 | 23.934792 | 24.120021 | 1.26 | 0.147 | 461–13800 | 0.46 | 0.417 | 69.083 | 0.052919999999999995 |
| dry | 0.51 | 438858 | 22.076000 | 24.036854 | 1.49 | 1.316 | 206–5470 | 0.223 | 125.000 | 672.000 | 0.75 |
| dry | 0.583 | 703248 | 0.476000 | 2.107771 | 1.04 | 1.569 | 210–6300 | 0.273 | 11.000 | 430.000 | 0.75 |
| hit | 0.592 | 675953 | 11.037104 | 11.214979 | 1.47 | 0.121 | 510–12700 | 0.358 | 0.417 | 56.875 | 0.043559999999999995 |
| hit | 0.657 | 675951 | 27.029708 | 27.275229 | 0.93 | 0.264 | 370–10700 | 0.43 | 0.417 | 124.083 | 0.09504 |
| dry | 0.717 | 453383 | 20.023000 | 21.620333 | 1.08 | 1.479 | 356–9900 | 0.197 | 9.000 | 340.000 | 1.12 |
| dry | 1.056 | 592388 | 1.572000 | 2.509750 | 1.21 | 0.775 | 460–12500 | 0.073 | 48.000 | 330.000 | 0.51 |
| IR | 0.008 | 340598 | 3.046000 | 3.563500 | 1.25 | 0.414 | 215–7210 | 1 | 2.000 | 107.646 | – |

## Source ledger

Source names, credits, URLs and rights are from the supplied manifests. A is `realistic_refs/combat_v053/wav48`. B is `realistic_refs/wav48`. The links are for attribution only. No downloads are needed.

| Key | Library | Local WAV | Credit and link | Manifest rights |
|---|---|---|---|---|
| 147879 | A | `fs_underwater_boom_147879.wav` | [DepthBomb_06.aif by ZeSoundResearchInc.](<https://freesound.org/s/147879/>) | CC0 1.0 Public Domain Dedication |
| 159402 | A | `fs_underwater_boom_159402.wav` | [OverheadExplosion.wav by noirenex](<https://freesound.org/s/159402/>) | CC0 1.0 Public Domain Dedication |
| 178734 | A | `fs_water_rush_178734.wav` | [Rushing River Water.aif by jc144940](<https://freesound.org/s/178734/>) | CC0 1.0 Public Domain Dedication |
| 218888 | B | `fs_218888.wav` | [Door Smash 3 by qubodup (CC0)](<https://freesound.org/s/218888/>) | CC0 |
| 324924 | A | `fs_underwater_boom_324924.wav` | [Depth Charges Kaboom SFX by Renovatio871](<https://freesound.org/s/324924/>) | CC0 1.0 Public Domain Dedication |
| 335976 | B | `fs_335976.wav` | [metal-gate-slam by newagesoup (CC0)](<https://freesound.org/s/335976/>) | CC0 |
| 336009 | B | `fs_336009.wav` | [Sharp Explosion Weird_Natural_reverb by Rudmer_Rotteveel (CC0)](<https://freesound.org/s/336009/>) | CC0 |
| 340598 | A | `fs_armor_clang_340598.wav` | [Metallic_Slamming_Heavy_Many.wav by mickyman5000](<https://freesound.org/s/340598/>) | CC0 1.0 Public Domain Dedication |
| 406197 | B | `fs_406197.wav` | [door metal big heavy close kinda slam thud echo offmic by kyles (CC0)](<https://freesound.org/s/406197/>) | CC0 |
| 429130 | A | `fs_hull_creak_429130.wav` | [Spring Loaded Metal Door Creak Open Close 02 by leonelmail](<https://freesound.org/s/429130/>) | CC0 1.0 Public Domain Dedication |
| 438510 | A | `fs_ricochet_shred_438510.wav` | [G33-04-Rifle Cracks with Ricochet.wav by craigsmith](<https://freesound.org/s/438510/>) | CC0 1.0 Public Domain Dedication |
| 438534 | A | `fs_fire_roar_438534.wav` | [G33-28-Multiple Explosions.wav by craigsmith](<https://freesound.org/s/438534/>) | CC0 1.0 Public Domain Dedication |
| 438858 | A | `fs_flak_crack_438858.wav` | [G55-04-Cannon Wind.wav by craigsmith](<https://freesound.org/s/438858/>) | CC0 1.0 Public Domain Dedication |
| 451708 | A | `fs_hull_creak_451708.wav` | [school bus truck int back door open, close metal creak groan2.flac by kyles](<https://freesound.org/s/451708/>) | CC0 1.0 Public Domain Dedication |
| 453383 | A | `fs_steel_stress_453383.wav` | [metal shop hoist chains thick rattle pull on track1.flac by kyles](<https://freesound.org/s/453383/>) | CC0 1.0 Public Domain Dedication |
| 458015 | B | `fs_458015.wav` | [big thunder clap by seth-m (CC0)](<https://freesound.org/s/458015/>) | CC0 |
| 483166 | A | `fs_hull_creak_483166.wav` | [Gate Creak 2.mp3 by recklessgoomba](<https://freesound.org/s/483166/>) | CC0 1.0 Public Domain Dedication |
| 486037 | A | `fs_fire_roar_486037.wav` | [R30-04-Large Guns Fire Shells Explode.wav by craigsmith](<https://freesound.org/s/486037/>) | CC0 1.0 Public Domain Dedication |
| 487143 | A | `fs_metal_rip_487143.wav` | [R29-28-Large Metal Vehicle Crashes.wav by craigsmith](<https://freesound.org/s/487143/>) | CC0 1.0 Public Domain Dedication |
| 505113 | B | `fs_505113.wav` | [Thunder, Close by Fission9 (CC0)](<https://freesound.org/s/505113/>) | CC0 |
| 519008 | A | `fs_underwater_boom_519008.wav` | [Water Explosion by Sheyvan](<https://freesound.org/s/519008/>) | CC0 1.0 Public Domain Dedication |
| 523022 | A | `fs_water_rush_523022.wav` | [Rushing River Loop by ThanksForTheInspiration](<https://freesound.org/s/523022/>) | CC0 1.0 Public Domain Dedication |
| 534023 | B | `fs_534023.wav` | [Thunderclap by Fission9 (CC0)](<https://freesound.org/s/534023/>) | CC0 |
| 582631 | B | `fs_582631.wav` | [Long Crackle 04 by ironcross32 (CC0)](<https://freesound.org/s/582631/>) | CC0 |
| 592388 | A | `fs_metal_shred_592388.wav` | [Car Crash (with Glass) by magnuswaker](<https://freesound.org/s/592388/>) | CC0 1.0 Public Domain Dedication |
| 610933 | A | `fs_ice_crack_610933.wav` | [Glass Screen Protector Breaking &amp; Cracking by unfa](<https://freesound.org/s/610933/>) | CC0 1.0 Public Domain Dedication |
| 675256 | A | `fs_metal_rip_675256.wav` | [S30-29 Car crashes into metal sign.wav by craigsmith](<https://freesound.org/s/675256/>) | CC0 1.0 Public Domain Dedication |
| 675600 | A | `fs_ricochet_shred_675600.wav` | [S18-30 Machine gun ricochets.wav by craigsmith](<https://freesound.org/s/675600/>) | CC0 1.0 Public Domain Dedication |
| 675793 | A | `fs_flak_crack_675793.wav` | [S29-04 Submarine ballast tubes blowing out explosively; good bangs.wav by craigsmith](<https://freesound.org/s/675793/>) | CC0 1.0 Public Domain Dedication |
| 675850 | A | `fs_metal_tear_675850.wav` | [S37-27 Various side swipes and metallic crashes; fire or steam.wav by craigsmith](<https://freesound.org/s/675850/>) | CC0 1.0 Public Domain Dedication |
| 675951 | A | `fs_armor_impact_675951.wav` | [S31-15 Shooting gallery; hitting metal targets.wav by craigsmith](<https://freesound.org/s/675951/>) | CC0 1.0 Public Domain Dedication |
| 675953 | A | `fs_ricochet_shred_675953.wav` | [S25-16 Machine gun ricochets.wav by craigsmith](<https://freesound.org/s/675953/>) | CC0 1.0 Public Domain Dedication |
| 685417 | A | `fs_explosion_artillery_685417.wav` | [explosion 5.wav by Logicogonist](<https://freesound.org/s/685417/>) | CC0 1.0 Public Domain Dedication |
| 703247 | A | `fs_armor_clang_703247.wav` | [Big falling debris (crash) by xkeril](<https://freesound.org/s/703247/>) | CC0 1.0 Public Domain Dedication |
| 703248 | A | `fs_armor_clang_703248.wav` | [Fall debris (crash) by xkeril](<https://freesound.org/s/703248/>) | CC0 1.0 Public Domain Dedication |
| 721072 | B | `fs_721072.wav` | [thunder sharp dry crack 2 by cognito perceptu (CC0)](<https://freesound.org/s/721072/>) | CC0 |
| 750166 | A | `fs_hydraulic_hiss_750166.wav` | [Fire Extinguisher Spraying by DataJuggler](<https://freesound.org/s/750166/>) | CC0 1.0 Public Domain Dedication |
| 760050 | A | `fs_water_rush_760050.wav` | [Rushing Waterfall by Colonnades](<https://freesound.org/s/760050/>) | CC0 1.0 Public Domain Dedication |
| 812592 | B | `fs_812592.wav` | [Clang by qubodup (CC0)](<https://freesound.org/s/812592/>) | CC0 |
| 869468 | A | `fs_explosion_heavy_869468.wav` | [Experimental_Explosion_8 by SignatureSoundsOrg](<https://freesound.org/s/869468/>) | CC0 1.0 Public Domain Dedication |
| 877023 | A | `fs_underwater_boom_877023.wav` | [Underwater Explosion by CAT-FOX_ALEX](<https://freesound.org/s/877023/>) | CC0 1.0 Public Domain Dedication |
| 878048 | A | `fs_hull_creak_878048.wav` | [Long Metal creaking by AyaDrevis](<https://freesound.org/s/878048/>) | CC0 1.0 Public Domain Dedication |
| Air_duster_short | B | `wm2_catapult_air_Air_duster_short_ogg.wav` | [File:Air duster short.ogg](<https://upload.wikimedia.org/wikipedia/commons/d/d5/Air_duster_short.ogg>) | Public domain |
| Artemis | B | `wm2_catapult_rocket_Artemis_II_Live_Launch_Coverage_-_Pad_Camera_Site_4_KSC.wav` | [File:Artemis II Live Launch Coverage - Pad Camera Site 4 (KSC-20260401-AU-LMM01-0001-Artemis II Live Launch Coverage Pad Camera Site 4).wav](<https://upload.wikimedia.org/wikipedia/commons/d/d9/Artemis_II_Live_Launch_Coverage_-_Pad_Camera_Site_4_%28KSC-20260401-AU-LMM01-0001-Artemis_II_Live_Launch_Coverage_Pad_Camera_Site_4%29.wav>) | Public domain |
| Boiler | B | `wm3_radiator_steam2_Boiler_gas_heater_ogg.wav` | [File:Boiler gas heater.ogg](<https://upload.wikimedia.org/wikipedia/commons/7/78/Boiler_gas_heater.ogg>) | Public domain |
| Can_of | B | `wm2_catapult_air_Can_of_compressed_air_ogg.wav` | [File:Can of compressed air.ogg](<https://upload.wikimedia.org/wikipedia/commons/0/02/Can_of_compressed_air.ogg>) | Public domain |
| Ice-Calv | B | `noaa_Ice-Calving-AWI-Van-Opzeeland-03-ice-calving-clip.wav` | [NOAA Ocean Sound: Ice-Calving-AWI-Van-Opzeeland-03-ice-calving-clip.mp3](<https://www.fisheries.noaa.gov/s3/2023-04/Ice-Calving-AWI-Van-Opzeeland-03-ice-calving-clip.mp3>) | US Gov Public Domain (NOAA) |
| Pile | B | `noaa_Pile-driving-high-level-MarthasVineyardFerryTerminal-NOAA-PAGroup-02-Rowell-pile-driving-clip.wav` | [NOAA Ocean Sound: Pile-driving-high-level-MarthasVineyardFerryTerminal-NOAA-PAGroup-02-Rowell-pile-driving-clip.mp3](<https://www.fisheries.noaa.gov/s3/2023-04/Pile-driving-high-level-MarthasVineyardFerryTerminal-NOAA-PAGroup-02-Rowell-pile-driving-clip.mp3>) | US Gov Public Domain (NOAA) |
| Quake | B | `noaa_Quake-NOAA-Kline-01-amplified-LPfilter200-earthquake-clip.wav` | [NOAA Ocean Sound: Quake-NOAA-Kline-01-amplified-LPfilter200-earthquake-clip.mp3](<https://www.fisheries.noaa.gov/s3/2023-04/Quake-NOAA-Kline-01-amplified-LPfilter200-earthquake-clip.mp3>) | US Gov Public Domain (NOAA) |
| Quiet-AWI | B | `noaa_Quiet-AWI-Van-Opzeeland-02-quiet-ocean-clip.wav` | [NOAA Ocean Sound: Quiet-AWI-Van-Opzeeland-02-quiet-ocean-clip.mp3](<https://www.fisheries.noaa.gov/s3/2023-04/Quiet-AWI-Van-Opzeeland-02-quiet-ocean-clip.mp3>) | US Gov Public Domain (NOAA) |
| Steam_engine | B | `wm_radiator_steam_Steam_engine_ogg.wav` | [File:Steam engine.ogg](<https://upload.wikimedia.org/wikipedia/commons/6/6c/Steam_engine.ogg>) | Public domain |
| bubbles | B | `wm2_sub_water_Water_bubbles_chortling_ogg.wav` | [File:Water bubbles chortling.ogg](<https://upload.wikimedia.org/wikipedia/commons/4/4b/Water_bubbles_chortling.ogg>) | Public domain |
