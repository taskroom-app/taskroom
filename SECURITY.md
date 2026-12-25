# Security

## Report a problem

Please do not open a public issue for a security problem. Write to **taskroomapp@outlook.com**, or use **Report a vulnerability** on the Security tab of this repository if you see that button.

Say which version you use, what happens, and how to reproduce it. You will get an answer by email, and credit in the release notes if you want it.

Only the [latest release](https://github.com/taskroom-app/taskroom/releases/latest) gets fixes.

## What the app can and cannot do

- It runs with your normal user rights, never asks for administrator rights, and cannot touch windows of programs that run as administrator.
- It makes no internet connection. Links to the Microsoft Store open in the Store app or your browser, and only when you click them.
- `taskroomctl` talks to the app through a named pipe on your computer. Only your own Windows account can use it, and network connections to it are refused.
- It reads window titles to show them in lists, but does not save them. What it does save is listed under [Privacy](README.md#privacy).

## Check your download

The files are not code-signed. Every release has a `SHA256SUMS.txt`. [How to compare it](README.md#install). A checksum shows that your file is the one on the release page. It does not replace a signature.
