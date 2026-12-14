# The StardewPilot website

One static page that introduces StardewPilot, in the mod's four languages (English at the root, `/zh`, `/fr`, `/ru`): a notice board on a wooden wall. Type and frames follow the game's own menus; the pixel art is drawn for the site, and the fonts are open-licence. It loads nothing from another site and needs no JavaScript.

```sh
node website/build.ts                              # writes website/dist
python3 -m http.server -d website/dist 8080        # look at it: http://localhost:8080
```

The video under the sign is made here too, with no footage of the game in it:

```sh
node website/video.ts                              # all four languages, about 90 seconds each
node website/video.ts en --sheet /tmp/sheet.png --every 30   # a contact sheet, to look before encoding
```

`website/dist` is plain files: any static host can serve it (one that answers range requests plays the video in Safari without `_worker.js`). It is served from Cloudflare Pages at https://getstardewpilot.pages.dev:

```sh
node website/build.ts && wrangler pages deploy website/dist --project-name getstardewpilot --branch main
```

| Path | What |
| --- | --- |
| `build.ts` | Checks that every language has English's keys, that the font subset holds every Chinese character used, and that each language has its screenshots; then writes the pages and copies fonts and images. |
| `src/page.ts` | The page, as a function of one language's strings. |
| `src/site.css` | Styles. Font sizes are whole multiples of each font's pixel grid, so the text stays crisp. |
| `src/ranges.js` | For Cloudflare Pages only: answers partial requests for the video, which Safari needs before it plays one (Pages answers them with the whole file). `build.ts` copies it to `dist/_worker.js`, and `dist/_routes.json` sends only `/assets/video/*` to it. |
| `src/sprites.ts` | The pixel sprites (mascot, icons), as inline SVG. |
| `src/trailer.js` | The video tour, drawn frame by frame on a 320x180 canvas: a farm, a mine and the site's frames, all original pixel art. Each frame is a function of its number. |
| `locales/<lang>.json` | Every string on the page. A new string goes into all four. |
| `assets/shots/<lang>/` | Screenshots of the real game running the mod, in each language. The README uses the English ones. |
| `assets/shots/common/` | Screenshots that are the same in every language, for the features new in 0.5.0: taken in the dev sandbox during their playtests, with test gold cropped out. |
| `shots.sh` | Retakes one language's screenshots; its header says what it needs (the Linux dev setup). |
| `fonts.py` | Makes `assets/fonts/`: subsets of Fusion Pixel (body, with Chinese) and Jersey (titles), with their licences. Run it after adding Chinese text. |
| `video.ts` | Renders the video tour into `assets/video/<lang>.mp4` and its poster `<lang>.png`, in each language's strings (the `video` part of the locale). Needs a headless Chrome and an ffmpeg with libx264; its header says how to look at single frames. Run it after changing `src/trailer.js` or those strings. |
| `art.ts` | Draws the social preview (`assets/og.png`) and the README's banner and icons (`assets/readme/`). |

The game's own font is not used: it is part of the game's art. Fusion Pixel is the closest open-licence match.
