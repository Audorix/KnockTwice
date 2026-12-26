# Assets

| File | Used for |
| --- | --- |
| `social-preview.png` | GitHub social preview (Settings > General > Social preview), 1280 × 640 |
| `social-preview.html` | Source of the social preview image |
| `team-chat.png`, `website-chat.png`, `support-inbox.png` | Pictures in the main README: version 1.2.1 with invented people and companies |

To regenerate the image after editing the HTML (Windows, Microsoft Edge):

```powershell
& "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe" --headless=new --hide-scrollbars --force-device-scale-factor=1 --window-size=1280,640 --screenshot="$PWD\docs\assets\social-preview.png" "file:///$PWD/docs/assets/social-preview.html"
```

Then upload it again in the repository settings.
