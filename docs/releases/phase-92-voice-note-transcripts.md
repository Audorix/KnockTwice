# Phase 92: Voice notes as text

People can have a voice note turned into text. The text appears under the voice note, on the web and in the mobile app,
for everybody who can read the message. See [ADR-056](../ADR.md#adr-056-voice-notes-as-text) for the decisions.

> **Not tried with a real provider yet.** This phase was tested with a simulated one. The checks to make are at the end
> of this page.

## Switching it on

It is off in every organization, also where [speech to text](phase-91-speech-to-text-and-ai-jobs.md) is already on. An
owner opens **Settings** → **Speech to text** → **Voice notes in chats** and chooses **Allow voice notes**. Administrators
see the setting but cannot change it. The change is written to the audit log.

## Using it

- Under a voice note there is **Turn into text**. It is there in chats, threads and, for agents, support cases.
- It works for voice notes and other audio files: WebM, Ogg, MP4/M4A, MP3 and WAV, up to five minutes and 25 MB. Longer
  recordings and videos follow in Phase 93.
- The first time, the app says who receives the recording and asks. It asks again when the receiver changes, and once
  per browser or phone.
- While it is being worked on, whoever asked can cancel. If it fails, the reason is shown and anybody can try again.
- The text is marked as written by AI. If nobody speaks, "No words were recognized" is shown.
- Everybody gets the same text, and it is sent and counted once.

## Who receives what

| Content | Receiver |
| --- | --- |
| A voice note somebody asks for | The provider chosen by the organization, under a neutral name |
| Other voice notes, videos and files | Nobody |
| Personal chats and temporary private chats | Nobody; the function is not there |

The person who recorded a voice note is not asked. Owners are told this before they allow it.

## Access and deletion

- The text has the same access as the message.
- Deleting the message deletes the text at once and ends a running request. Message retention, deleting an organization
  and the other ways a message goes do the same. If a deleted message is restored, the text does not come back; it can
  be asked for again.
- A forwarded voice note is a new file without the text.
- Switching voice notes off cancels what waits or runs. Texts that exist stay. The owners' try-out is not affected.
- Customers of a support case do not see the text in the chat window of the website, but the API delivers it with the
  message.

## API

- `PUT /api/v1/organizations/{id}/ai/speech/voice-notes` with `{ allowed }`, owners only. The settings have `voiceNotes`.
- `GET /api/v1/conversations/{id}/transcription`: whether the caller can ask here, and who receives the recording.
- `GET`, `POST /api/v1/attachments/{id}/transcript` and `POST …/transcript/cancel`: state (`none`, `waiting`, `running`,
  `done`, `failed`, `cancelled`), text and error. `POST` answers 202.
- Attachments of messages have `transcript`: null without a text, empty when nobody speaks. A finished text arrives as
  `MessageUpdated` and in `/api/v1/changes`.

New error code: `ai_voice_note_too_long`.

## Upgrading

The migration `Phase92VoiceNoteTranscripts` adds the table `attachment_transcripts` and the columns
`ai_settings.voice_notes` and `ai_jobs.attachment_id`. Nothing is sent until an owner allows it and somebody asks.

## Known limits

- The text cannot be corrected or searched yet. That is Phase 94.
- Conversation exports do not contain it.
- Voice notes are worked on one after the other in each organization, together with the owners' try-outs.

## To check with real providers

1. Voice notes from Chrome, Firefox, Safari and the mobile app, and an MP3 file.
2. A voice note of almost five minutes: does the provider answer in time?
3. Voice notes in each language your people speak, and one without speech.
4. The mobile app on an iPhone and an Android phone.
