# Cloud answers in Ask RiseUp

Ask RiseUp can have its answers written by Claude, a cloud AI from Anthropic. Claude reads the RiseUp guides for the person's role and writes a reply in English or Bangla. A Banglish question gets its answer in Bangla script.

This is **off by default**. When it is off, unavailable or over its daily limit, Ask RiseUp uses the prepared guides exactly as before, with or without the [local AI](local-ai.md). Matching and the safety check never use the cloud.

## Switch it on

1. Give the server access to a Claude Console account. This account is separate from claude.ai and is billed per use. Choose one:
   - On your own computer, install the [ant CLI](https://platform.claude.com/docs/en/cli-sdks-libraries/cli/quickstart) and sign in:

     ```
     ant auth login   # or set ANTHROPIC_API_KEY
     ```

   - On a server, create an API key in the Claude Console and put it in the server's secret store as `ANTHROPIC_API_KEY` or `Ai__Cloud__ApiKey`. Never commit it.
2. Turn the feature on for this computer:

   ```
   dotnet user-secrets set "Ai:Cloud:Enabled" "true" --project src/RiseUp.Web.UI
   ```

3. Restart RiseUp and ask a question. The answer should be labelled **RiseUp guide · written by AI**.

If the standard guide appears instead, look for `Cloud guide` in the server log. It names the kind of failure, never the question or the key. To switch the feature off, set the same value to `false`.

User secrets load only in Development. Elsewhere, use the environment variable `Ai__Cloud__Enabled=true`.

## Settings

| Setting | Default | Meaning |
|---|---|---|
| `Ai:Cloud:Enabled` | `false` | Sends questions to Claude |
| `Ai:Cloud:Model` | `claude-opus-5-6` | The Claude model. `claude-sonnet-5-6` and `claude-haiku-5-5` cost less |
| `Ai:Cloud:ApiKey` | empty | Leave empty to use `ANTHROPIC_API_KEY` or the `ant` sign-in |
| `Ai:Cloud:DailyLimit` | `200` | Questions sent for everyone together in one UTC day |
| `Ai:Cloud:MemberDailyLimit` | `30` | Questions sent for one signed-in person. All guests together share twice this number |

The counts are kept in memory. They restart with the app, and each server counts separately. Set a monthly spend limit in the Claude Console as well.

## Cost

This is an estimate from the size of the founder guides (about 14,000 characters) and Anthropic's list prices in December 2026. It has not been measured on a real bill.

| Model | One question |
|---|---|
| `claude-opus-5-6` | about 1 to 3 US cents |
| `claude-sonnet-5-6` | about half of that |
| `claude-haiku-5-5` | about a tenth of a cent |

Questions asked within a few minutes of each other cost less, because the guides are cached. The default model needs Anthropic's 30-day data retention. If its safety check declines a harmless question, Anthropic may answer with a second model it recommends. Haiku has no second model.

## What is sent

| Sent | Not sent |
|---|---|
| The question and up to four recent exchanges from this chat | Name, email address, phone number or account number |
| The role, and the guides for that role | Private messages, pitches, posts or documents |
| Check statuses, whether the page is published, credits or waiting requests, profile views and unread counts | Review comments, payments or anything about other members |

Email addresses, numbers of ten or more digits, and text such as `password: …` are removed first. This cannot catch everything, so the panel asks people to leave personal details out. RiseUp does not store or log the chat. When the feature is on, the panel and the Privacy Policy say so.

## How answers are checked

- The application chooses the guides and creates every button. Claude can only name a guide from that list.
- An answer is shown only if it is complete, in the right language, free of web addresses and formatting codes, and uses only numbers found in the guides, account figures or chat. Otherwise the prepared guide appears.
- A number check cannot find every mistake. Claude can still word a rule wrongly, which is why the panel says that AI can make mistakes.
- After a connection failure the cloud is skipped for 30 seconds. After a key, credit or model error it is skipped for 5 minutes. The prepared guide answers at once during that time.
- One answer may take up to 20 seconds. The person can stop it or ask something else.

## Tests

`CloudGuideTests` and `CloudAssistantIsDisclosedAndFallsBackToThePreparedGuide` use simulated replies and send nothing:

```
dotnet test RiseUp.slnx -c Release --filter "FullyQualifiedName~CloudGuide|FullyQualifiedName~CloudAssistant"
```

`RealClaudeAnswersFromTheGuides` asks the real Claude four questions and costs a few cents. It runs only when `RISEUP_CLAUDE_TESTS=1`, and uses `ANTHROPIC_API_KEY` or the `ant` sign-in. Set `RISEUP_CLAUDE_MODEL` to compare another model. Read some answers in Bangla yourself before showing them to members.
