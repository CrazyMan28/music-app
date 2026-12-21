# Setting up the AI (free options)

MusicApp uses an AI to understand requests like "sad songs like Someone Like You" or "that 90s song
with the whistling". You need **one** of the options below. They are all free. Pick the one that
fits you best:

| Option | Device | Needs an account? | Works offline? |
|---|---|---|---|
| [1. A local model on your PC](#option-1-a-local-model-on-your-windows-pc) | Windows, Linux | No | Yes |
| [2. A model on your phone](#option-2-a-model-on-your-android-phone) | Android | No | Yes |
| [3. A free Mistral account](#option-3-a-free-mistral-account) | All | Yes | No |
| [4. OpenRouter (free models)](#option-4-openrouter-free-models) | All | Yes | No |

Finding and downloading songs always needs internet. Only the "understanding your request" part can
run offline.

---

## Option 1: a local model on your Windows PC

The AI runs on your own computer with a free program called **Ollama**. No account, no key, nothing
leaves your PC.

1. Download Ollama from **https://ollama.com/download** and install it like any other program.
   It then runs quietly in the background (you see a small llama icon near the clock).
2. Open a terminal: press the **Windows key**, type `cmd`, and press **Enter**.
3. Type this and press **Enter**. It downloads a model of about 2 GB, so it takes a few minutes:

   ```
   ollama pull llama3.2
   ```

   Older or slower PC? Use this smaller model instead (about 1 GB, faster, a bit less clever):

   ```
   ollama pull qwen2.5:1.5b
   ```

4. Open **MusicApp → Settings → AI provider** and choose **Local model (Ollama / LM Studio)**.
5. Press the **Ollama** button. The app tests the connection and picks your model for you.
   You see "Connected to Ollama". If you downloaded more than one model, choose it under **Model**.

That's it. Answers can take a little while on an older PC, especially the first one while the model
loads.

**"Ollama isn't running"?** Start Ollama from the Start menu and press **Test connection** again.

### Alternative: LM Studio

If you prefer a program with buttons instead of a terminal:

1. Download **LM Studio** from **https://lmstudio.ai** and install it.
2. In LM Studio, search for a model (for example "Llama 3.2 3B" or "Qwen2.5 1.5B") and download it.
3. Go to the **Developer** tab and start the server (it should say *Running* on port 1234). Load your model.
4. In **MusicApp → Settings → AI provider**, choose **Local model (Ollama / LM Studio)** and press
   **LM Studio**. Then choose your model under **Model**.

This works the same way on Linux (Ollama's download page has the Linux install command).

---

## Option 2: a model on your Android phone

The phone can run a small AI by itself. No account, no key, works in flight mode.

1. Open **MusicApp → Settings → AI engine** and choose **On-device**.
2. Tap **On-device models** and download one:

   | Model | Download | Pick it if |
   |---|---|---|
   | **Qwen 2.5 · 0.5B** | about 550 MB | Your phone is older or has 4 GB of memory. Fastest. |
   | **Qwen 2.5 · 1.5B** (recommended) | about 1.6 GB | Most phones from the last few years (6 GB of memory or more). Noticeably better picks. |
   | **Phi-4 mini · 3.8B** | about 3.9 GB | A flagship phone with 8 GB of memory or more. Best answers. |

   Use Wi-Fi: these are big downloads.
3. Go back to the AI tab and ask for music.

Library chat (the AI that can edit your playlists) needs one of the other options. Discover and
"Name that song" work with the on-device model.

---

## Option 3: a free Mistral account

Mistral is the AI the app was built with. It gives the best answers.

1. Go to **https://console.mistral.ai** and sign up.
2. Choose the free **Experiment** plan when Mistral offers it. It may ask you to confirm your phone
   number. (Mistral changes its plans from time to time; if there is no free plan for you, use option
   1, 2 or 4 instead.)
3. Open **https://console.mistral.ai/api-keys**, press **Create new key**, and copy the key.
4. In **MusicApp → Settings → AI provider**, choose **Mistral AI**, paste the key, and press
   **Test connection**.
5. Under **Model**, keep **mistral-small-latest**. It is fast and good enough for music.

---

## Option 4: OpenRouter (free models)

OpenRouter gives you one key for many different AI models, and some of them are free.

1. Go to **https://openrouter.ai** and sign up.
2. Open **https://openrouter.ai/keys**, press **Create key**, and copy it.
3. In **MusicApp → Settings → AI provider**, choose **OpenRouter**, paste the key, and press
   **Test connection**. The app loads the model list and picks a free model for you.
4. Free models are the ones whose name ends in **`:free`**. They are listed first under **Model**.

Free models have a daily limit. If the app says the limit is reached, wait until tomorrow or pick
another free model under **Model**.

---

## Using MusicApp on your phone and PC together

You can keep your songs, playlists and likes the same on all your devices. The quick way, with your
PC as the host:

1. On the PC: **Settings → Sync → Host sync on this computer**, switch it on, and press
   **Show pairing code**.
2. On the phone: **Settings → Sync → Scan QR code**, and scan the code on the PC screen.

Done - the phone and PC now sync by themselves. More details (and a way to sync while the PC is off)
are in [sync.md](sync.md).

**API keys and AI settings never sync.** They stay on the device you typed them on. So each device
needs its own AI setup: for example a local model (option 1) on the PC and an on-device model
(option 2) on the phone, or the same Mistral/OpenRouter key pasted on both.
