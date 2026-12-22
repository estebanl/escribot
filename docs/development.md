# Releases and shared development

Every merge to `main` is released by [`deploy.yml`](../.github/workflows/deploy.yml), with nothing to promote by hand:

1. CI runs on the merged code, and the app image is built once.
2. The image is deployed to [development](https://dev.escribot.lorolabs.com) on Google Cloud Run.
3. The dev checks run against the live site: it is healthy and answers as this commit (`release` in `GET /api/config`), [`test-isolation.mjs`](../scripts/test-isolation.mjs) passes, and [`e2e/smoke.mjs`](../e2e/smoke.mjs) signs up and writes in the Builder in a browser.
4. If CI and the dev checks pass, the same image is deployed to Azure, and then the browser app to Cloudflare. If anything fails, production keeps its current version.

Releases run one at a time. A newer merge replaces one that is still waiting, and includes it.

If the monthly budget has stopped dev, the release skips dev with a warning and goes to production once CI passes. Any other dev failure stops the release.

**Putting an earlier version back.** Choose **Release → Run workflow** on `main` and give the full SHA of the commit that was released. The image and browser app of that commit go straight to production, with the Azure setup and settings that are on `main` now. The next merge releases `main` again, so revert the faulty change there too.

**Dev and production run the same image.** They differ only in settings, which live in GitHub's `development` and `production` environments. Dev has no email, billing, Google or Apple sign-in, or platform AI key, so those are not tried before production. `REQUIRED_FEATURES` in `deploy.yml` lists the ones production must have: if one lacks a setting, the new version refuses to start and names it, and the old version stays. Neither are changes to `infra/`, which CI only checks for errors.

# Operating shared development

The service scales from zero to two instances. Firestore and the private file bucket persist across revisions. Keep the existing encryption secret stable so saved provider keys remain readable. Never copy production secrets or data into development.

## One-time setup

1. Verify ownership of `dev.escribot.lorolabs.com` with the Google account managing Cloud Run. Map the hostname to the existing service in us-east4. Publish the records returned by Cloud Run in Cloudflare as DNS only. Wait for the managed certificate and check HTTPS before switching the public URL. Direct Cloud Run domain mapping is in preview.
2. Limit GitHub's `development` environment to the `main` branch. Configure the Google federation provider for this repository, the main ref, the development environment subject and the `deploy.yml` workflow. Keep deployer and runtime identities separate. The deployer pushes to Artifact Registry and deploys the service as the runtime identity. The runtime accesses Firestore, the private bucket and its Secret Manager secrets.
3. Set the environment variable `PUBLIC_URL` to https://dev.escribot.lorolabs.com. Use GitHub development environment secrets for the following identifiers so Actions masks them in public logs. Set `DEV_PROJECT_ID`, `DEV_REGION`, `DEV_SERVICE`, `DEV_IMAGE` (full repository path without tag), `DEV_FIRESTORE_DATABASE`, `DEV_FILES_BUCKET`, `DEV_RUNTIME_SERVICE_ACCOUNT`, `DEV_DEPLOYER_SERVICE_ACCOUNT`, `DEV_WORKLOAD_IDENTITY_PROVIDER` and `DEV_ENCRYPTION_SECRET` (secret name only). Keep the three [Firestore TTL policies](../server/docs/data-model.md) active.
4. Optionally set `DEV_GOOGLE_CLIENT_ID` and `DEV_GOOGLE_CLIENT_SECRET_NAME` together, registering the public URL followed by `/api/auth/callback/google`. Set `DEV_GEMINI_SECRET_NAME` to enable a dedicated platform key. Supply values only in Secret Manager and grant the runtime access. Existing verified-account rules for platform AI still apply.

## Recover dev

To redeploy dev, rerun the latest **Release** run in Actions with all jobs.

Dev images are tagged `sha-<commit>`, so find a revision by its image tag in Cloud Run. Set SERVICE, PROJECT_ID and REGION locally from the corresponding development settings and REVISION to the last healthy revision. If the new revision fails, inspect Cloud Run logs and route traffic to the previous healthy revision with `gcloud run services update-traffic "$SERVICE" --project "$PROJECT_ID" --region "$REGION" --to-revisions "$REVISION=100"`. This leaves stored data in place. After deploying a fix, restore automatic routing with the same command using `--to-latest` in place of `--to-revisions` and check health again.

## Monthly budget and manual recovery

Cloud Billing tracks this project's monthly spend after credits in CAD. Default billing recipients get actual-spend alerts at CA$2.50, CA$4 and CA$5. The budget also sends periodic updates to a dedicated Pub/Sub topic. Its authenticated push subscription invokes the private [budget handler](../infra/dev-budget/server.mjs). At CA$4 the handler sets only the development app to manual scaling with zero instances. A stopped service stays stopped across month boundaries, and releases skip it until it is resumed.

Cost reporting is delayed, so charges can exceed CA$5. Firestore, storage, the handler and other services in the project may still incur costs. External AI providers bill separately.

Before restarting, check the billing report and resolve the source of spend. Set PROJECT_ID, REGION and SERVICE to the development app's settings. To resume after a new Pacific billing month begins, run:

```sh
gcloud run services update "$SERVICE" --project="$PROJECT_ID" --region="$REGION" --scaling=auto
```

To explicitly accept further charges for the rest of the current month, add `--update-labels="budget-resumed=$(TZ=America/Los_Angeles date +%Y-%m)"` to that command. The override expires with the month. Without it, the next over-budget notification will stop the app again. Check the public health endpoint after recovery.

### Maintaining the handler

Run `node --test infra/dev-budget/handler.test.mjs`. Build the Dockerfile with only `infra/dev-budget` as context. Deploy the image separately from the app with internal ingress, authenticated invocation, zero minimum and one maximum instance. Supply PROJECT_ID, REGION, SERVICE (the target app), BUDGET_ID (the budget UUID) and VALIDATE_ONLY. Only the exact string `false` enables changes. Use a separate test subscription and validation mode for synthetic threshold messages. Never publish synthetic over-budget messages to a live subscription.

The push identity requires Cloud Run Invoker on the handler. The handler identity needs run.services.get and run.services.update on the app and Service Account User on its runtime identity. Cloud Billing publishes to the topic. Check the handler's logs for delivery failures and verify the app's scaling state after a shutdown request. Delivery retries on HTTP errors.
