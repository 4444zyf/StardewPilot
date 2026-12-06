# Voice spike

December 4, 2026. Recorded-file tests on the six-core Linux VM for [section 5 of the Brave features design](2026-12-04-brave-features-design.md).

## Beijing Qwen token plan

The existing key authenticates on `https://token-plan.cn-beijing.maas.aliyuncs.com/compatible-mode/v1`. The model list advertises speech, but the tested synthesis calls produced no WAV. The probe used only the existing key and Beijing endpoint. It kept the credential in the probe process environment and recorded selected response fields.

| Route | Model and request | HTTP | Result |
| --- | --- | ---: | --- |
| `GET /models` | List models | 200 | 23 models. Speech IDs were `qwen-audio-3.0-tts-plus`, `qwen-audio-3.0-realtime-plus`, and `qwen-audio-3.0-asr-flash`. |
| `POST /audio/speech` | `qwen-audio-3.0-tts-plus`, English and Chinese, `voice: Cherry` and `response_format: wav` | 400, 400 | `InvalidParameter` in both languages. A diagnostic retry returned the same error and referred to a URL. |
| `POST /audio/speech` | Same TTS model, English, `response_format: url`, omitted format, and nested `input.text` with `input.voice` | 400, 400, 400 | `InvalidParameter` for all three shapes. |
| `POST /chat/completions` | `qwen-audio-3.0-realtime-plus`, English and Chinese, streaming text and WAV modalities | 200, 200 | JSON responses with no usable audio payload. |
| `POST /audio/transcriptions` | `qwen-audio-3.0-asr-flash`, multipart upload of Piper's 2.0 s `water-fish-en.wav` | 404 | `NotFound` after 3.20 s. No transcript. |

Ten API requests total. None returned 401 or 403. The responses exposed no billing, quota, or rate limit hints. The catalog establishes model visibility on this key. Working speech routes and separate billing remain unverified. Use local speech for the next prototype. The cloud path needs a documented working request on this plan before the mod can depend on it.

## Local speech on recorded files

Piper 1.9.0 generated one clip per phrase with `en_US-lessac-low` and `zh_CN-huayan-medium`. The testbed ffmpeg converted the clips to 16 kHz mono PCM WAV and mixed seeded white noise into a copy of each clip. The script matches noise RMS to speech RMS over the entire clip and checks the mixed waveform is within 0.05 dB of 10 dB SNR without clipping.

The multilingual faster-whisper 1.2.1 base model ran in CPU INT8 with four threads, beam size one, and a supplied English or Mandarin language. Each timed call reads the WAV and exhausts the transcription iterator. Each file has five decodes. Model load times cover the constructor from files already on disk. Peak RAM is the whole process high-water RSS and includes the runtime and its libraries. Piper, the other Piper voice, and Whisper run in separate serial processes. Each checks `pgrep -x StardewModdingA` before loading and waits for any game to exit.

English accuracy uses word edits. Mandarin uses character edits because the reference has no spaces. Exact matches ignore case and punctuation and normalize the traditional forms of a few characters in the test phrases. The parser also accepts a numeral 5 for “five.” The clean source and its noisy copy share one synthetic voice. The results say how this setup handles these fixtures.

The VM exposes six Intel Xeon Gold 6152 vCPUs and about 5.8 GiB of RAM. Both co-op processes exited before any model loaded. The one-minute load average was 8.14 as the Whisper test began, just after the co-op run ended. These are file timings from one run on this VM. The effect of sharing resources with the game remains unknown.

The first faster-whisper launch loaded the model but PyAV 19.0.2 rejected faster-whisper's `metadata_errors` argument on its first file. The reported run reads and scales the PCM samples with Python's `wave` module and NumPy inside each timed call, then passes the samples directly to Whisper.

| Piper voice | Load s | Synthesis per clip s | Peak process MiB | Clip length s |
| --- | ---: | ---: | ---: | ---: |
| `en_US-lessac-low` | 1.64 | 0.073–0.426 | 165.4 | 0.736–2.416 |
| `zh_CN-huayan-medium` | 1.24 | 0.060–0.252 | 183.7 | 0.836–2.229 |

| Engine | Piper file | Transcript | Exact | Edits / units | Parser matched | Median s |
| --- | --- | --- | --- | ---: | --- | ---: |
| faster-whisper base | `water-fish-en.wav` | Water the crops then go fishing. | yes | 0/6 | yes | 1.263 |
| faster-whisper base | `water-fish-en.noisy.wav` | Water the crops then go fishing. | yes | 0/6 | yes | 1.339 |
| faster-whisper base | `bed-en.wav` | Code to bed | no | 1/3 | no | 1.409 |
| faster-whisper base | `bed-en.noisy.wav` | Very good. | no | 3/3 | no | 2.125 |
| faster-whisper base | `buy-en.wav` | by 5 parsnips seeds at peers. | no | 4/6 | no | 1.674 |
| faster-whisper base | `buy-en.noisy.wav` | by 5 parsnips seeds at fios. | no | 4/6 | no | 1.431 |
| faster-whisper base | `water-fish-zh.wav` | 現叫水再去釣魚 | no | 2/7 | no | 1.282 |
| faster-whisper base | `water-fish-zh.noisy.wav` | 現教神再去教育 | no | 5/7 | no | 1.223 |
| faster-whisper base | `bed-zh.wav` | 去睡觉 | yes | 0/3 | yes | 1.324 |
| faster-whisper base | `bed-zh.noisy.wav` | 去睡觉 | yes | 0/3 | yes | 1.505 |
| Qwen ASR flash | `water-fish-en.wav` | HTTP 404 | — | — | — | 3.198 |


The fixture labels `water-fish-en`, `bed-en`, and `buy-en` stand for “water the crops then go fishing”, “go to bed”, and “buy five parsnip seeds at Pierre's”. `water-fish-zh` and `bed-zh` stand for “先浇水再去钓鱼” and “去睡觉”. `.noisy` identifies the 10 dB SNR copies.

Whisper loaded in 1.23 s and used 348.1 MiB peak RSS. Across 50 decodes, the median was 1.36 s and the range was 1.07–2.58 s. The six files with 2–2.42 s of audio had per-file medians of 1.22–1.67 s. All five decodes of each file agreed. The cloud row shows the time for a single rejected request.

Whisper got 2 of 5 clean commands and 2 of 5 noisy commands exactly right. English word accuracy was 67% clean and 53% noisy. Mandarin character accuracy was 80% clean and 50% noisy. The parser matched the same four files. The English watering-and-fishing phrase worked in both files. Whisper misheard the Mandarin equivalent, so the bilingual target remains open. A transcript error here could change or drop the requested action. Keep the exact-phrase parser for the next trial and ask the player to retry or review unexpected transcripts. Check a small Whisper model or a recognition vocabulary for these commands against human recordings before choosing a default.

## Release-to-job latency

The campaign runner saved four pi sessions under `campaign-e2e/pi-profile/StardewPilot/pi/sessions/` in the testbed. For `qwen-token-plan-cn/qwen4-max` at medium thinking, pi's assistant `durationMs` records give 63 successful responses with a median of 10.62 s, a 90th percentile of 20.35 s, and a range of 3.90–33.40 s. The first successful response in each session took 8.74–11.21 s. Three aborted responses were excluded. The four sessions were self-play, with longer prompts and different work than a short voice command. They establish the cost of the observed pi setup. The day records contain request counts and whole-run time. Dividing them would also count in-game work.

A pi request at those timings already exceeds the 3 s budget. With Whisper already loaded, the observed decode range plus a 0.2 s allowance gives about 1.27–2.78 s to start the first job on a matched phrase. Loading Whisper on release adds about 1.23 s before import and worker startup overhead. A persistent worker makes the timing plausible. Recognition accuracy and the live test still determine whether the feature meets the target. A short, recognized command can take the parser path and send the first job directly to the bridge. Reserve 0.2 s in the budget for capture finalization and dispatch on an idle game. This is a planning allowance. The bridge runs the tool on an update tick through `MainThread.Run`, and `JobRunner.Start` captures the start time and raises `JobBegan`. Measure release to `JobBegan` on the live machine. Open menus and confirmations can delay movement or action even after the job is recorded as started.

The prototype in the testbed normalizes case, punctuation, and a few traditional Chinese characters, then looks up the whole utterance. It maps the two watering-and-fishing phrases to `water_crops` on the Farm followed by `fish` at the Beach. The bedtime phrases map to `go_to_bed`. The seed order maps to `buy_items` with 5 Parsnip Seeds at `SeedShop`. It accepts both “five” and “5” and declines other counts and negated commands. Five batches of 50,000 calls, with a result check on every call, took a median of 10.3 µs per call, with batch averages of 7.8–11.8 µs. The prototype only returns calls. A live implementation should run the second job after the first succeeds and cancel the sequence on player takeover or a failed step. Use the existing tool guards and confirmations. Show unmatched speech as text and let the player send it to pi or retry.

## Capture and playback

The VM has `parecord`, `paplay`, and `pactl`. It lacks `pw-record`, `arecord`, and `wpctl`. `pactl info` returns “Connection refused.” `/dev/snd` contains the sequencer and timer, with no PCM capture or playback devices.

Add optional keyboard and controller `SButton` bindings next to `ChatKey` in [ModConfig.cs](../mod/StardewPilot/ModConfig.cs). Hook them in [ModEntry.cs](../mod/StardewPilot/ModEntry.cs) alongside `OnButtonPressed`, with a corresponding SMAPI `ButtonReleased` subscription. The campaign board shows controller menu navigation via `SnappyMenus`. The routine start binding shows how a configurable gamepad button reaches the global SMAPI handler. Check for conflicts with chat, movement, tools, and takeover. Start only on the primary screen in a loaded save with the player in control. Treat focus loss, disconnect, title return, or a maximum hold time as cancellation. Block capture and playback during unattended self-play.

Use paired bridge notifications with a capture ID and an agent acknowledgment for the overlay microphone mark. The pi extension already listens for notifications in [index.ts](../agent/src/index.ts). Keep it as the bridge client and route capture control over local IPC to an audio worker owned by the wrapper. The wrapper's [supervisor](../agent/src/wrapper/supervisor.ts) currently supervises pi and drains its RPC stdout. A dedicated IPC channel keeps audio independent of pi's model requests. Give each recording one owner because `BridgeServer.Broadcast` sends to every connected client. A Linux worker can spawn `parecord --raw --rate=16000 --channels=1 --format=s16le`, buffer a bounded clip, and wrap it as WAV on release. Stop the child and discard the buffer if the capture is cancelled. A persistent recognizer avoids load on the release path.

Put the transcript and response into the overlay. For a matched command, a short acknowledgment can come from the job status. For chat, speak at most two sentences after the reply arrives. Playback should start after the job dispatch and stop when a new recording starts. Use Piper for a first live playback check and `paplay` on a machine with working PulseAudio or PipeWire's PulseAudio service.

A machine with a microphone and speakers still needs to test English and Mandarin with human speakers, room noise, game audio, keyboard and controller hold/release, clipped syllables, feedback, and audio device failures. Measure cold startup and warm release-to-job time while Stardew is running. Check both that the correct sequence starts within 3 s and that the spoken reply is intelligible.

## Reproducing the file tests

The testbed's `voice-spike/` directory contains the WAVs under `audio/` and the downloaded models and Python environment. `local.py` generates the fixtures and times recognition. `summarize.py` checks WAV format and reads the raw results from `piper-en.jsonl`, `piper-zh.jsonl`, and `whisper.jsonl`. `parser-demo.py` verifies and times the five reference phrases. `pi-timing.py` reads only the recorded session timings. `cloud.jsonl` records the HTTP probe outcomes.
