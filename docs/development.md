# Operating shared development

The service scales from zero to two instances. Firestore and the private file bucket persist across revisions. Keep the existing encryption secret stable so saved provider keys remain readable. Never copy production secrets or data into development.

## One-time setup

1. Verify ownership of `dev.escribot.lorolabs.com` with the Google account managing Cloud Run. Map the hostname to the existing service in us-east4. Publish the records returned by Cloud Run in Cloudflare as DNS only. Wait for the managed certificate and check HTTPS before switching the public URL. Direct Cloud Run domain mapping is in preview.
2. Limit GitHub's `development` environment to the `dev` branch. Configure the Google federation provider for this repository, the dev ref, the development environment subject and the deploy-dev workflow. Keep deployer and runtime identities separate. The deployer pushes to Artifact Registry and deploys the service as the runtime identity. The runtime accesses Firestore, the private bucket and its Secret Manager secrets.
3. Set the environment variable `PUBLIC_URL` to https://dev.escribot.lorolabs.com. Use GitHub development environment secrets for the following identifiers so Actions masks them in public logs. Set `DEV_PROJECT_ID`, `DEV_REGION`, `DEV_SERVICE`, `DEV_IMAGE` (full repository path without tag), `DEV_FIRESTORE_DATABASE`, `DEV_FILES_BUCKET`, `DEV_RUNTIME_SERVICE_ACCOUNT`, `DEV_DEPLOYER_SERVICE_ACCOUNT`, `DEV_WORKLOAD_IDENTITY_PROVIDER` and `DEV_ENCRYPTION_SECRET` (secret name only). Keep the three [Firestore TTL policies](../server/docs/data-model.md) active.
4. Optionally set `DEV_GOOGLE_CLIENT_ID` and `DEV_GOOGLE_CLIENT_SECRET_NAME` together, registering the public URL followed by `/api/auth/callback/google`. Set `DEV_GEMINI_SECRET_NAME` to enable a dedicated platform key. Supply values only in Secret Manager and grant the runtime access. Existing verified-account rules for platform AI still apply.

## Deploy and recover

Push through a PR to dev. To redeploy, rerun the latest dev head run with all jobs in Actions. Once the workflow reaches main, choose **Deploy development → Run workflow → dev**. Other refs cannot deploy. Check the revision in the run summary, then check `/alive`, `/health`, the Development badge and registration. Run `BASE_URL=https://dev.escribot.lorolabs.com node scripts/test-isolation.mjs` with Node 22 or newer. It creates disposable accounts and writes data.

Use the deployed commit in the run summary to find its revision by image tag in Cloud Run. Set SERVICE, PROJECT_ID and REGION locally from the corresponding development settings and REVISION to the last healthy revision. If the new revision fails, inspect Cloud Run logs and route traffic to the previous healthy revision with `gcloud run services update-traffic "$SERVICE" --project "$PROJECT_ID" --region "$REGION" --to-revisions "$REVISION=100"`. This leaves stored data in place. After deploying a fix, restore automatic routing with the same command using `--to-latest` in place of `--to-revisions` and check health again.
