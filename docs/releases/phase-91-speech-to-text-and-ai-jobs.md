# Phase 91: Speech to text and background AI jobs

An organization can connect a provider that turns recordings into text, also a server of its own. An owner tries it
with a short recording in the settings. The recording goes through a new queue that later AI functions use as well.
See [ADR-055](../ADR.md#adr-055-speech-to-text-and-a-queue-for-ai-jobs) for the decisions.

> **Voice notes** can be turned into text since [Phase 92](phase-92-voice-note-transcripts.md). This phase was tested with a simulated provider only; the
> checks to make with real ones are at the end of this page.

## Switching it on

It is off in every organization. An owner opens **Settings** → **Speech to text** and enters:

| Field | Value |
| --- | --- |
| Address | The API base URL of a service with OpenAI's interface for transcriptions, for example `https://api.openai.com/v1`, or of a server of your own that offers the same interface |
| Model | The name the service uses, for example `gpt-transcribe` or `whisper-1` |
| API key | If the service needs one |
| Minutes of audio per month | At least 1 |

Claude is not offered here, because it takes no recordings. Before saving, one second of silence is sent. The rules for
addresses and keys are those of [translation](phase-88-ai-providers.md): public `https` addresses only, unless
`Integrations:AllowPrivateNetworks` is on, and a key that is stored encrypted and never shown again.

Installation administrators can set up a provider in the administration under **Providers** → **Speech to text**
(`AI:Speech:Provider`, `Endpoint`, `Model`, `ApiKey`). It may be in the server's own network. Organizations can choose
it when **Offer AI provider to organizations** is on.

## Who receives what

| Content | Receiver |
| --- | --- |
| A recording an owner makes in the settings to try it | The provider chosen by the organization |
| Voice notes, files, personal chats, temporary private chats | Nobody |

The recording is sent under a neutral name, without the person's name.

## Trying it

**Record** takes up to one minute. The owner listens to it first and then sends it with **Turn into text**. Only that
owner sees the result, not other owners. The recording is deleted as soon as the text is there or the try-out is
cancelled. A failed one keeps its recording for **Try again**. After 24 hours everything is deleted.

## The queue

- A job is **waiting**, **running**, **done**, **failed** or **cancelled**. The page shows it and looks again every two
  seconds.
- If the provider does not answer or receives too many requests, the job is tried again after 15 seconds and after one
  minute. After three attempts it has failed. Other errors, such as a wrong key, end it at once.
- **Cancelling** ends the request to the provider within seconds. Nothing that still arrives is saved.
- **Switching off** cancels every waiting and running job of the organization and deletes their recordings.
- An organization has one job running at a time, so that nobody blocks the others. One server runs two at the same
  time; `AI:JobsAtOnce` changes that.
- Jobs are kept in the database, so they survive a restart. If a server disappears, another one takes over its job
  after a minute.

## Limit and usage

The server measures how long a recording is. If the file does not say, it is estimated from its size, rather too long
than too short. Owners get an email at 80% and at 100% of the limit, as for translation. The recording that passes the
limit is still worked on. A recording that was cancelled after it was sent counts, because providers may charge for it;
failed attempts do not.

## API

- `GET`, `PUT`, `DELETE /api/v1/organizations/{id}/ai/speech`: settings and usage, as for `translation`, with
  `monthlyMinuteLimit` instead of `monthlyTokenLimit` and `audioSeconds` instead of tokens.
- `GET`, `POST`, `DELETE /api/v1/organizations/{id}/ai/speech/trial`: the caller's try-out. `POST` takes one file, WebM,
  Ogg, MP4 or WAV, up to one minute and 5 MB.
- `POST …/trial/{jobId}/cancel` and `…/retry`.

New error codes: `ai_minutes_invalid`, `ai_audio_invalid`, `ai_audio_too_long`, `ai_job_running`, `ai_job_not_found`,
`ai_job_not_failed`, `ai_job_interrupted`.

## Upgrading

The migration `Phase91AiJobs` adds the tables `ai_jobs` and `ai_job_audio`. Nothing is sent anywhere until an owner
switches it on.

## Known limits

- A running job shows no percentage: the interface gives none for a single recording.
- A backup made while a try-out waits or has failed contains its recording.
- When the server stops in the middle of a request, its minutes stay counted until the end of the month, and the job is
  sent again.
- The settings are on the web only. The mobile app does not show them.

## To check with real providers

1. A hosted service: switch on, record a sentence in each language your people speak, and compare the minutes with the
   provider's own count.
2. A server of your own, as an organization's provider or the installation's.
3. Recordings from Chrome, Firefox and Safari, which use different formats.
4. A wrong key, and a server that is switched off while a recording waits.
