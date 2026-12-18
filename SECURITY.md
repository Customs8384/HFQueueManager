# Security policy

## Reporting a vulnerability

Please do not open a public issue for a security problem. Use GitHub's **Report a vulnerability** button on the repository's **Security** tab (private vulnerability reporting). If that is not available, contact the maintainer through the address on their GitHub profile.

Include the version, what you found, and how to reproduce it. You will get an acknowledgement as soon as the maintainer can; this is a spare-time project, so there is no guaranteed response time.

## Supported versions

Only the latest release receives fixes.

## How the app handles your Hugging Face token

- It is sent only to `huggingface.co`, `www.huggingface.co` and `hf.co`, over HTTPS. Redirects to other hosts (the download CDN) are followed without it.
- It is never placed on a command line. curl receives it through a private temporary header file that is deleted when curl exits; files left by a crash are swept on the next run.
- It is never written to the logs: `hf_...` strings are redacted from every console line, and the interface log records button and checkbox labels but never text-box contents.
- If you choose to save it, it is stored in `%APPDATA%\HFQueueManager\settings.ini` as `ApiTokenProtected`, encrypted with Windows DPAPI for your user account. Another Windows user or another PC cannot decrypt it.
- It can instead come from the environment (`HF_TOKEN`, `HUGGING_FACE_HUB_TOKEN`, `HUGGINGFACE_API_TOKEN`) or from `%USERPROFILE%\.cache\huggingface\token` if you do not enter one.

## What is out of scope

- **Malware running as you.** DPAPI protects the saved token from other users and from a copied settings file, not from a program running in your own session.
- **Tampering with a folder and its manifest together.** `.hfqm.json` and the console log CRC32 checks detect accidents (truncation, bit flips, mixed-up copies), not deliberate edits. Neither is signed.
- **The contents of the models you download.** The app verifies that files match what Hugging Face published. It does not scan them. Treat model files, especially pickle-based formats, as untrusted code.

## Hardening tips

- Use a fine-grained, read-only Hugging Face token.
- Prefer the environment variable or the DPAPI-protected setting over leaving a token in shell history.
- Keep the Target Root on a share that only your account can write to.
