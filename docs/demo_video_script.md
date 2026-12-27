# Demo video

`docs/demo.mp4` is 1 min 54 s, 1920x1080, without sound, with captions on screen. It was made by driving the real portal in Chrome with a script (`tools/demo/record.py`) and saving what the browser painted. The system was started freshly with its normal settings: the ERP is read every 15 seconds, and data counts as old after 60. Each person has a browser window of their own.

What is not as it would be for a visitor:

- **Three waits are shortened**, from 90 seconds to 3 in all: twice until the ERP was read again, once until the data counted as old. The end card says so.
- **One answer is thrown away on purpose** by the script, to show what a lost answer does. The caption says so.
- **The caption bar and the pointer are drawn into the page.** A recorded browser shows no pointer; it is at the real place of the mouse. For the caption bar, the recording browser sets the page's Content-Security-Policy aside. The portal itself is untouched.

## What it shows

Times are approximate.

| Time | On screen | Caption |
|---|---|---|
| 0:00 | Anna's open orders | Every order is a carriage on a rail. Red is how much later it will be |
| 0:10 | Order 12400105, on time. Then the date moves in the ERP | The open page follows by itself |
| 0:20 | "What changed" | Listed once per change, even if the ERP sends it again or in the wrong order |
| 0:27 | The ERP is switched off, the notice appears | The orders stay, with the time they are from |
| 0:39 | Ines, support: the page about the ERP connection | Support sees since when, and why |
| 0:43 | Anna reports a problem, the answer gets lost, she presses again | One request, not two |
| 1:03 | The ERP is back, the notice goes | Nobody has to do anything |
| 1:10 | Marco, from another company, opens the address of Anna's order | The same answer as for an order that does not exist |
| 1:15 | Ines and Jonas both have Anna's request open, and Ines answers first | Jonas is told what changed and by whom. Nothing was sent |
| 1:35 | Jonas takes over her state and leaves a note | The customer never sees it |
| 1:47 | End card | What was tested, the repository, and that no real SAP system was used |

## Checked

| On screen | Worked out by hand |
|---|---|
| Items of order 12400105 | 18 x 11.05 = 198.90; 10 x 171.25 = 1,712.50; 12.125 x 58.75 = 712.34 |
| Net total | 198.90 + 1,712.50 + 712.34 = 2,623.74 |
| "6 days later than you asked" | asked for 9 January, confirmed for 15 January |
| 46 orders, 21 deliveries | the same as in the stand-in |

## If you record it again

`tools/demo/record.sh var/takes/take1` starts a system of its own on ports 8355 to 8357, records and removes it. Then `sheet.py` for stills and `build.py var/takes/take1 docs/demo.mp4` for the film, which stops if pictures are missing. They need Playwright with Chrome, `imageio-ffmpeg`, and Pillow for the stills; none of them is a dependency of this project. The dates on screen depend on the day.
