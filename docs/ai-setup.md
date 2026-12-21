# Setting up the AI

MusicApp uses an AI to understand requests like "sad songs like Someone Like You" or "that 90s song
with the whistling". You only need **one** of the options below. Pick the one that fits you:

| Option | Works on | Costs | Account? | Offline? |
|---|---|---|---|---|
| [A. OpenRouter](#a-openrouter-free-models-or-pay-per-use) | Android, Windows, Linux | Free models, or a few cents | Yes | No |
| [B. Mistral](#b-mistral) | Android, Windows, Linux | Small prepaid credit | Yes | No |
| [C. AI on your phone](#c-ai-on-your-android-phone) | Android | Free | No | Yes |
| [D. AI on your PC](#d-ai-on-your-windows-or-linux-pc) | Windows, Linux | Free | No | Yes |

**Not sure?** Use **A (OpenRouter, free models)** to start in five minutes. Use **C** or **D** if you
want everything to stay on your own device.

Finding and downloading songs always needs internet. Only the "understanding your request" part can
run offline.

Where things are in the app: the tabs at the bottom are **Library**, **Search**, **AI** and
**Settings**.

---

## A. OpenRouter (free models, or pay per use)

OpenRouter gives you one key for hundreds of AI models. Some of them are free.

### 1. Make an account

1. Go to **https://openrouter.ai** and press **Sign in** (top right).
2. Sign up with Google, GitHub or your email.

### 2. Free or paid? (you can skip this)

- **Free:** do nothing. Free models have a name that ends in **`:free`**. You get about **50
  requests a day** (20 a minute). You can see them all at **https://openrouter.ai/models?q=free**.
- **More free requests:** add **$10 of credit** once at **https://openrouter.ai/settings/credits**.
  Free models then allow about **1000 requests a day**, and you still pay nothing for them.
- **Paid models:** with credit you can also use paid models. One request costs a tiny fraction of a
  cent with the models below.

### 3. Create a key

1. Open **https://openrouter.ai/keys**.
2. Press **Create key** (it may say **Create API key**). Give it a name, like `MusicApp`.
3. Copy the key. It starts with `sk-or-`. **You only see it once**, so paste it into the app right
   away (next step).

### 4. Put the key in the app

1. Open **Settings**. Find the **AI provider** section.
2. Tap **OpenRouter**.
3. Paste your key into **API key** and save it.
4. Press **Test connection**. The app loads the model list and picks a free model for you.
5. You see **Connected**. Done.

### 5. Pick a model (optional)

Under **Model**, free models are listed first. Good choices (checked December 2026):

| Model | Cost | Notes |
|---|---|---|
| `google/gemma-4-31b-it:free` | Free | Good all-rounder. Also works with Library chat. |
| `mistralai/mistral-small-3.2-24b-instruct` | Needs credit, very cheap | Fast and reliable. |
| `google/gemini-2.5-flash-lite` | Needs credit, very cheap | Fast, good with music knowledge. |

Free models come and go. If one disappears, press **Test connection** again and pick another free
one from the list.

---

## B. Mistral

Mistral is the AI the app was first built with. It gives very good answers.

> **Heads-up: Mistral's API is not free.** Mistral's **Free mode** only covers its own chat apps
> (Vibe and Studio). A free account *can* create a key, but every request from MusicApp then fails
> with **HTTP 402** ("no API usage") until you add **prepaid credit** (or have a Pro/Team plan).
> A few euros lasts a very long time for music requests. If you want free, use option A, C or D.

### 1. Make an account

1. Go to **https://console.mistral.ai**.
2. Press **Sign up** and use Google, Microsoft, Apple or your email. With email, open the
   confirmation link Mistral sends you.
3. If it asks for a **workspace** or **organization** name, type anything (for example
   `MusicApp`).

### 2. Add credit (needed for the API)

1. In the console, open **Billing** (left menu, or under **Admin / Organization**).
2. Choose **Pay-as-you-go** and add a payment card.
3. Buy a small amount of **credits**, for example **€5**. Requests from MusicApp then take a tiny
   amount from it.

### 3. Create the key

1. Open **https://console.mistral.ai/api-keys** (or **API Keys** in the left menu).
2. Press **New key** (older screens say **Create new key**).
3. **Name:** `MusicApp`. **Expiration:** pick "never", or a date far away. Leave everything else as
   it is.
4. Press **Create** and **copy the key right away**: Mistral shows it **only once**. If you lose it,
   just make a new one.

### 4. Put the key in the app

1. Open **Settings**. In **AI engine**, make sure **Cloud AI** is selected.
2. Under **AI provider**, tap **Mistral AI**.
3. Paste the key into **API key**.
4. Press **Test connection**. You see **Connected**.
5. Under **Model**, keep **`mistral-small-latest`**. It is fast and good enough for music. Other
   choices: `ministral-8b-latest` (cheaper, a bit simpler) or `mistral-medium-latest` (smarter,
   costs more). The old `open-mistral-nemo` has been retired by Mistral, so don't use it.

### If it doesn't work

| What the app says | What it means | Fix |
|---|---|---|
| **HTTP 402** / "needs credit" | The account has no credit for the API | Do step 2 (add credit) |
| **HTTP 401** / "rejected the key" | The key is wrong, deleted or expired | Make a new key (step 3) and paste it again |
| **HTTP 429** / "too many requests" | You sent a lot of requests quickly | Wait a minute and try again |

---

## Trying it out (any option)

1. Open the **AI** tab and tap **Discover songs**.
2. Make sure **Discover** is selected at the top, then type a request. For example:

   > upbeat songs like Mr. Brightside

3. The AI answers with a short list of songs, for example "The Killers - Somebody Told Me",
   "Arctic Monkeys - I Bet You Look Good on the Dancefloor", "Franz Ferdinand - Take Me Out"...
4. Press **Download all** to get every song, or **Save playlist** to keep the whole list as a
   playlist. To get just one song, tap it and choose **Download to playlist**. **Regenerate** gives
   you a fresh list.

Can't remember a title? Tap **Name that song** and describe it, like
"that 90s song with the whistling and a guy in a hat". The AI guesses the exact song and shows
matches to pick from.

---

## C. AI on your Android phone

The phone runs a small AI by itself. No account, no key, works in flight mode.

1. Open **Settings**. In **AI engine**, tap **On-device**.
2. Tap **On-device models**.
3. Pick a model by how much memory (RAM) your phone has. Not sure? Look in your phone's
   **Settings → About phone**.

   | Model | Download | Pick it if your phone has |
   |---|---|---|
   | **Qwen 2.5 · 0.5B** | about 550 MB | 4 GB of RAM, or it is older. Fastest. |
   | **Qwen 2.5 · 1.5B** (Recommended) | about 1.6 GB | 6 GB of RAM or more. Most phones from the last few years. |
   | **Phi-4 mini · 3.8B** | about 3.9 GB | 8 GB of RAM or more (flagship phones). Best answers. |

   If a model says **"May be too big for this phone"**, pick a smaller one.
4. Tap **Download**. **Use Wi-Fi**: these are big files. You can leave the app; it keeps downloading
   in the background.
5. When it says **Ready · runs offline**, tap **Use this model**.
6. Go to the **AI** tab and ask for music.

**Where is it stored?** Inside the app's own private storage on the phone. The Models screen shows
how much space models use and how much is free. Uninstalling the app deletes them too.

**Deleting a model:** open **Settings → On-device models** and tap **Delete** (or the bin icon) next
to the model. You can download it again any time.

**Note:** Library chat (the AI that can edit your playlists) needs option A or B. **Discover** and
**Name that song** work with the phone model.

---

## D. AI on your Windows or Linux PC

### Built into the app (newer versions)

If your version of MusicApp shows **Settings → AI engine → On-device models** on the PC:

1. Open it and pick a model. **Qwen 2.5 1.5B** is a good start for most PCs. Pick a smaller one on
   an old or slow PC, a bigger one if you have 16 GB of RAM or more.
2. Download it (use a fast connection; it is over 1 GB), then choose it.
3. Ask for music in the **AI** tab.

Don't see it? Use Ollama or LM Studio below. They work the same, just with a separate program.

### Ollama (free program)

1. Download Ollama from **https://ollama.com/download** and install it.
   - **Windows:** run the installer. Ollama then runs in the background (small llama icon near the
     clock).
   - **Linux:** open a terminal and run the command shown on that page:
     `curl -fsSL https://ollama.com/install.sh | sh`
2. Open a terminal. On Windows: press the **Windows key**, type `cmd`, press **Enter**.
3. Type this and press **Enter**. It downloads about 2 GB, so it takes a few minutes:

   ```
   ollama pull llama3.2
   ```

   Older or slower PC? Use this smaller one instead (about 1 GB, faster, a bit less clever):

   ```
   ollama pull qwen2.5:1.5b
   ```

4. In MusicApp, open **Settings → AI provider** and tap **Local model (Ollama / LM Studio)**.
5. Tap the **Ollama** button. That fills in the address **`http://localhost:11434/v1`**.
6. Press **Test connection**. You see **Connected**, and the app picks your model. If you downloaded
   more than one, choose it under **Model**.

The first answer can take a while, because the model has to load.

**Removing an Ollama model:** run `ollama rm llama3.2` (use the name you downloaded).

### LM Studio (if you prefer buttons over a terminal)

1. Download LM Studio from **https://lmstudio.ai/download** and install it.
2. In LM Studio, search for a model (for example "Qwen2.5 1.5B" or "Llama 3.2 3B") and download it.
3. Go to the **Developer** tab, load your model and start the server. It should say *Running* on
   port 1234.
4. In MusicApp, open **Settings → AI provider → Local model (Ollama / LM Studio)** and tap
   **LM Studio**. That fills in **`http://localhost:1234/v1`**.
5. Press **Test connection**, then choose your model under **Model**.

---

## Something went wrong?

| What you see | What it means | What to do |
|---|---|---|
| "…rejected the API key" (401/403) | The key is wrong or was deleted. | Copy the key again with no spaces, or create a new one ([OpenRouter](https://openrouter.ai/keys), [Mistral](https://console.mistral.ai/api-keys)). Save, then **Test connection**. |
| "out of credits" or "no API usage left" (402) | The account has no money on it. | OpenRouter: pick a model ending in `:free`. Mistral: add credit, or switch to OpenRouter's free models. |
| "limit … reached" or "rate limit" (429) | Too many requests. Free models have a daily cap. | Wait a minute (or until tomorrow), or pick another free model under **Model**. |
| "doesn't have the model … any more" (404) | The model was removed. | Press **Test connection** to reload the list, then pick another model. |
| "Ollama isn't running" | The Ollama program is closed. | Start Ollama from the Start menu (Linux: `ollama serve`), then **Test connection**. |
| "LM Studio's server isn't running" | The server is off. | In LM Studio's **Developer** tab, start the server. |
| Phone or PC model is very slow, or the app closes while thinking | The model is too big for the device's memory. | Delete it and pick a smaller one (0.5B on the phone, `qwen2.5:1.5b` on the PC). Close other apps. |
| "The local model gave an answer the app couldn't read" | Small models sometimes get confused. | Try again or rephrase. A bigger model is more reliable. |
| Ollama on **another** PC can't be reached | That PC only listens to itself, or its firewall blocks it. | On that PC, set `OLLAMA_HOST=0.0.0.0:11434` ([how](https://docs.ollama.com/faq)), restart Ollama, and allow port 11434 in its firewall. In MusicApp, type `http://THAT-PC-NAME:11434/v1` as the **Server address**. |

---

## Privacy

- **Your keys stay on your device, encrypted.** They are never uploaded anywhere except straight to
  the AI service when you ask something.
- **Keys and AI settings never sync.** If you use MusicApp on your phone and your PC, set up the AI
  on each one (for example the phone model on the phone and Ollama on the PC, or the same OpenRouter
  key pasted on both).
- **Local AI (options C and D) never leaves your device.** Your requests are not sent anywhere.
- **Cloud AI (options A and B)** sends what you type (and, for Library chat, the details it needs
  about your songs) to OpenRouter or Mistral, so they can answer.

---

## Using MusicApp on your phone and PC together

You can keep your songs, playlists and likes the same on all your devices. The quick way, with your
PC as the host:

1. On the PC: **Settings → Sync → Host sync on this computer**, switch it on, and press
   **Show pairing code**.
2. On the phone: **Settings → Sync → Scan QR code**, and scan the code on the PC screen.

Done - the phone and PC now sync by themselves. More details (and a way to sync while the PC is off)
are in [sync.md](sync.md).
