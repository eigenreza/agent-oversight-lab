# Deployment files

`main.bicep` describes the only hosting the demo needs: an App Service plan on the free Linux tier and one web app on it. The deployment workflow in `.github/workflows/deploy.yml` publishes the demo to that app and runs only when the repository variable `DEPLOY_ENABLED` is set to `true`.

The demo runs in replay mode with nothing but these files. Live mode needs the application setting `GROQ_API_KEY` on the web app, set by hand; the key is never part of the repository or the workflow. Redeploying the template resets the app settings to its own list, so set the key again after that.

Free tier limits worth knowing: no always-on, a daily CPU quota, and a cold start after idle periods. The demo is built for that: pages read committed files, and live mode is capped by the budget guard.
