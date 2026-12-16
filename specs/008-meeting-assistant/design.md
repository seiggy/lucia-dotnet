# Meeting assistant

Status: draft. The slice described under "Slice" is built; the rest is design.

## Goal

A member starts a meeting in the desktop app, and Lucia listens through the microphone. During the meeting the app shows a live transcript. When it ends, a final pass over the whole recording tells speakers apart, and Lucia writes notes, outcomes, and next steps. The member labels the meeting with a title and account, and Lucia can recall it later: "what did we agree with Contoso last week?"

## Decisions

| Question | Decision |
| --- | --- |
| Audio source | The microphone only, for in-room meetings. System audio (remote participants) is later work. |
| Processing | Live: streamed to the Lucia server, which transcribes it on the Jetson. Final pass: the app sends its local recording to an audio.cpp server the member configures (on their own computer or another), which diarizes and transcribes the whole meeting. |
| Speakers | Found by the final pass over the whole recording, not guessed segment by segment. Enrolled household voices are named by Lucia; everyone else is `Speaker N` until the member names them. |
| Retention | Transcript, speakers, and notes are kept on the server. The recording stays only on the member's device, until they choose **Done naming**. The server never stores audio. |
| Owner | A meeting belongs to the member who recorded it. Only they can see, search, change, or delete it. |

## How a live meeting works

```mermaid
sequenceDiagram
    participant App as Desktop app
    participant WS as /api/me/meetings/live (WebSocket)
    participant Session as Meeting session
    participant Store as Meeting store
    participant LLM as Member's chat model

    App->>WS: start { title, account }
    loop While recording
        App->>WS: 16 kHz mono PCM frames
        WS->>Session: audio
        Session->>Session: VAD finds a speech segment
        Session->>Session: STT
        Session-->>App: segment { start, end, text }
    end
    App->>WS: stop
    Session->>LLM: transcript
    LLM-->>Session: summary, outcomes, next steps
    Session->>Store: meeting record
    WS-->>App: completed { meetingId, notes }
```

- **Segmenting:** the server's VAD (Silero through sherpa-onnx) splits the stream into speech segments.
- **Transcription:** each segment goes through the same STT engine the voice satellites use.
- **Speakers:** the live pass doesn't guess speakers. Guessing segment by segment, with no enrolled voice to compare against, kept starting new speakers mid-sentence. Speakers come from the final pass.
- **Notes:** when the meeting stops, the transcript goes to the member's chat model with a request for a summary, outcomes (decisions), and next steps (task, owner, due date). The member's model controls, budgets, and usage tracking apply as for any other request.
- **Failure:** if the connection drops, everything transcribed so far is kept and the meeting is saved as "interrupted", with notes generated from what was captured.

## Final pass

When the meeting stops, the app runs the final pass if **Settings → Meeting transcription** names an audio.cpp server. **Find speakers again** and **Re-transcribe with VibeVoice** run it again later, while the recording is still on the device.

```mermaid
sequenceDiagram
    participant App as Desktop app
    participant Audio as audio.cpp
    participant Lucia as Lucia server

    App->>Audio: upload the local recording (/v1/ui/upload)
    alt Nemotron (default)
        App->>Audio: /v1/tasks/run nemotron-diar (speaker_threshold 0.3, return_frame_probabilities)
        Audio-->>App: speaker_turns + speaker_probabilities artifact
        App->>Audio: upload the artifact
        App->>Audio: /v1/audio/transcriptions/details nemotron-asr (speaker_probabilities, speaker_mode masked)
    else VibeVoice
        App->>Audio: /v1/audio/transcriptions/details vibevoice-asr
    end
    Audio-->>App: speaker_turns with text
    App->>App: up to 20 s of each speaker's longest turns
    App->>Lucia: PUT /api/me/meetings/{id}/transcript { engine, segments, speakers + voice samples }
    Lucia->>Lucia: embed samples, match enrolled voices, number the rest
    Lucia->>Lucia: rewrite the notes
    Lucia-->>App: the meeting
```

- **Engines.** On the AMI meeting ES2004a (17 minutes, 4 speakers), on an RTX 4090:
  - Nemotron found all 4 speakers, with 22% diarization error and 1.1% speaker confusion, in about 10 s.
  - VibeVoice-ASR found all 4, with 28% diarization error and 1.7% confusion, in about 104 s. Its text is cleaner.
  - Most of the error is missed short backchannels. Nemotron is the default because it's faster and handles any length.
- **audio.cpp quirks** the app handles:
  - VibeVoice reports turn offsets in its 24 kHz frame while labelling them 16 kHz, so the app rescales when turns run past the recording.
  - VibeVoice's sound tags (`[Noise]`, `[Environmental Sounds]`) are dropped.
  - VibeVoice needs a model reload after an out-of-memory failure, and doesn't fit alongside the Nemotron models on 24 GB.
- **Naming.** Lucia compares each voice sample with enrolled, non-provisional household voices using the diarization threshold. The closest pair wins, so one voice names at most one speaker. Unmatched speakers become `Speaker 1`, `Speaker 2` in order of first speech. The member names them with **Edit**.
- **Track list.** While the recording is on the device, the meeting shows a lane per speaker with colored bars where they talk, their talk time, and one playhead. Clicking a lane, the scrubber, or a transcript line plays from there. **Done naming** deletes the recording; the transcript and notes stay.

## Data

A meeting record: id, member, title, account, start and end time, status, the final-pass engine (`transcription`, null for the live transcript), speakers (id, label, matched voice profile if any), transcript segments (start, end, speaker, text), and notes (summary, outcomes, next steps). It lives in the config database (SQLite or PostgreSQL) as one JSON row, with a lowercase search column built from title, account, speaker names, notes, and transcript.

## Recall ("second brain")

- **Member API:** list and search meetings by text and account, open one, rename it, relabel speakers, and delete it.
- **Assistant tool:** the V2 assistant gets a read-only `SearchMeetings` tool scoped to the member. It returns matching meetings' titles, dates, accounts, and notes. Search is a plain text match in the slice.
- **Later:** embeddings for semantic search, and writing meeting facts (account, participants, decisions, owners) into Neo4j Agent Memory when it's enabled, so they connect to the rest of the member's graph.

## Privacy

- Meetings are private to the member who recorded them. Administrators can't read them through the member API.
- Only household voice profiles are used to name speakers, and only to label the transcript. Guests and visitors stay "Speaker N".
- The app shows a recording indicator for the whole meeting. The member is responsible for telling participants they're being transcribed.
- Audio is never written to disk on the server. The device keeps its recording in `%LocalAppData%\LuciaMemberApp\meetings` until **Done naming** or the meeting is deleted. The final pass sends it to the audio.cpp server the member chose, and only voice samples (up to 20 s per speaker) reach Lucia.

## Slice

Built now: the WebSocket pipeline, the audio.cpp final pass with Nemotron and VibeVoice, voice matching, notes, the meeting store with SQLite and PostgreSQL providers, the member API, the assistant's search tool, and a Meetings page in the desktop prototype that records from the Windows microphone.

## Later work

- System audio capture (WASAPI loopback) so remote participants in Teams or Zoom calls are transcribed.
- Enrolling a voice profile from a labelled meeting speaker, so a named colleague is recognized next time.
- Live provisional speakers from Nemotron's streaming diarization.
- Semantic search and Agent Memory integration.
- Exporting notes to Markdown or OneNote.
