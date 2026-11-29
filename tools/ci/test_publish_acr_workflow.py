"""Contrato estático del workflow publish-only a ACR, sin red ni Azure."""
from __future__ import annotations

import re
import unittest
from pathlib import Path

WORKFLOW = Path(".github/workflows/publish-acr.yml")
CHECKOUT_ACTION = "actions/checkout@11d5960a326750d5838078e36cf38b85af677262"
AZURE_LOGIN_ACTION = "azure/login@a641126d1b8aa4d1fa005f4f92df94a3a4c4c906"
SOURCE_SHA = "52554130588705c1b2d7d2f9ccb129724dfbed15"
SOURCE_TREE = "989a0712a646b10d4841ec61ed45c1b0cf996964"


class PublishAcrWorkflowContractTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.text = WORKFLOW.read_text(encoding="utf-8")
        cls.normalized = cls.text.replace("\r\n", "\n")
        cls.before_jobs = cls.normalized.split("jobs:", 1)[0]
        cls.guard = cls.normalized.split("  guard:", 1)[1].split("  publish:", 1)[0]
        cls.publish = cls.normalized.split("  publish:", 1)[1]
        cls.on_block = cls.normalized.split("on:", 1)[1].split("permissions:", 1)[0]

    def test_solo_trigger_manual_y_sin_triggers_automaticos(self):
        triggers = re.findall(r"^  ([a-z_]+):$", self.on_block, re.M)
        self.assertEqual(triggers, ["workflow_dispatch"])
        for forbidden in (
            "push:",
            "pull_request:",
            "pull_request_target:",
            "workflow_run:",
            "repository_dispatch:",
            "schedule:",
            "workflow_call:",
            "release:",
        ):
            self.assertNotIn(forbidden, self.on_block)

    def test_input_confirmacion_exacto_sin_default(self):
        self.assertIn("confirm_publish:", self.on_block)
        self.assertIn("required: true", self.on_block)
        self.assertIn("PUBLISH_ACR_ONLY_5255413", self.on_block)
        self.assertNotIn("default:", self.on_block)

        inputs = re.findall(r"^      ([a-z0-9_]+):$", self.on_block, re.M)
        self.assertEqual(inputs, ["confirm_publish"])

        referenced_inputs = set(
            re.findall(r"github\.event\.inputs\.([a-z0-9_]+)", self.text))
        self.assertEqual(referenced_inputs, {"confirm_publish"})

        self.assertEqual(
            self.text.count("${{ github.event.inputs.confirm_publish }}"), 1)
        self.assertIn(
            "CONFIRM_PUBLISH: ${{ github.event.inputs.confirm_publish }}",
            self.guard)

    def test_guards_de_contexto(self):
        for variable in (
            "EVENT_NAME",
            "REPOSITORY",
            "REF",
            "IS_FORK",
            "RUNNER_ENVIRONMENT",
            "CONFIRM_PUBLISH",
        ):
            self.assertIn(f"{variable}:", self.guard)

        for comparison in (
            '[ "$EVENT_NAME" = "workflow_dispatch" ]',
            '[ "$REPOSITORY" = "unihome0412/unihome-backend" ]',
            '[ "$REF" = "refs/heads/main" ]',
            '[ "$IS_FORK" = "false" ]',
            '[ "$RUNNER_ENVIRONMENT" = "github-hosted" ]',
            '[ "$CONFIRM_PUBLISH" = "PUBLISH_ACR_ONLY_5255413" ]',
        ):
            self.assertIn(comparison, self.guard)

    def test_checkout_exacto_y_arbol_certificado(self):
        self.assertIn(SOURCE_SHA, self.publish)
        self.assertIn(SOURCE_TREE, self.text)
        self.assertIn('[ "$actual_tree" = "$SOURCE_TREE" ]', self.publish)
        self.assertIn(f"ref: {SOURCE_SHA}", self.publish)
        self.assertIn("fetch-depth: 0", self.publish)
        self.assertIn("persist-credentials: false", self.publish)
        self.assertNotIn("github.sha", self.text)
        self.assertIn("git rev-parse HEAD", self.publish)
        self.assertIn("git rev-parse 'HEAD^{tree}'", self.publish)
        self.assertIn("git rev-parse HEAD:Dockerfile", self.publish)
        self.assertIn("git rev-parse HEAD:.dockerignore", self.publish)
        self.assertIn("git status --porcelain", self.publish)

    def test_permisos_minimos(self):
        self.assertIn("permissions:\n  contents: read", self.before_jobs)
        self.assertIn("contents: read", self.publish)
        self.assertIn("id-token: write", self.publish)
        for forbidden in (
            "contents: write",
            "actions: write",
            "deployments: write",
            "packages: write",
            "pull-requests: write",
            "security-events: write",
        ):
            self.assertNotIn(forbidden, self.text)

    def test_oidc_environment_y_secretos_reutilizados(self):
        self.assertIn("needs: guard", self.publish)
        self.assertIn("environment: azure-dev", self.publish)
        self.assertNotIn("environment:", self.guard)
        self.assertIn("timeout-minutes: 5", self.guard)
        self.assertIn("timeout-minutes: 45", self.publish)
        self.assertIn(f"uses: {CHECKOUT_ACTION} # v4", self.text)
        self.assertIn(f"uses: {AZURE_LOGIN_ACTION} # v3.1.0", self.text)
        self.assertIn("client-id: ${{ secrets.AZURE_CLIENT_ID }}", self.text)
        self.assertIn("tenant-id: ${{ secrets.AZURE_TENANT_ID }}", self.text)
        self.assertIn(
            "subscription-id: ${{ secrets.AZURE_SUBSCRIPTION_ID }}",
            self.text)

        secret_refs = set(re.findall(r"secrets\.([A-Z0-9_]+)", self.text))
        self.assertEqual(
            secret_refs,
            {"AZURE_CLIENT_ID", "AZURE_TENANT_ID", "AZURE_SUBSCRIPTION_ID"},
        )

        lower = self.text.lower()
        self.assertNotIn("client-secret", lower)
        self.assertNotIn("azure_client_secret", lower)
        self.assertNotIn("creds:", lower)

    def test_sin_despliegue_ni_mutaciones_azure(self):
        lower = self.text.lower()
        forbidden = (
            "az containerapp",
            "containerapp update",
            "containerapp revision",
            "containerapp ingress",
            "containerapp secret",
            "az deployment",
            "az group create",
            "az group delete",
            "az role assignment",
            "deploy-azure",
            "workflow_run:",
            "repository_dispatch:",
            "az acr build",
            "az acr import",
            "az acr delete",
            "az acr manifest",
            "az acr repository",
            "az acr show",
            "management.azure",
            "--build-arg",
            "--cache-from",
            "--cache-to",
            "continue-on-error",
        )
        for token in forbidden:
            self.assertNotIn(token, lower)
        self.assertNotIn(":latest", lower)
        self.assertEqual(self.text.count("|| true"), 1)

    def test_lecturas_acr_solo_data_plane(self):
        self.assertIn(
            'az acr login --name "$ACR_NAME" --expose-token', self.text)
        self.assertIn("oauth2/token", self.text)
        self.assertIn("/v2/${IMAGE_REPOSITORY}/tags/list", self.text)
        self.assertIn("/v2/${IMAGE_REPOSITORY}/manifests/", self.text)
        self.assertIn("/v2/${IMAGE_REPOSITORY}/blobs/", self.text)
        self.assertIn("docker-content-digest:", self.text)
        self.assertIn("acr_head_digest", self.text)
        self.assertIn("acr_manifest", self.text)
        self.assertIn("acr_blob", self.text)
        self.assertNotIn("management.azure", self.text)

    def test_token_acr_efimero_sin_password_en_argv(self):
        self.assertIn("acr_refresh_token()", self.text)
        self.assertIn("acr_access_token()", self.text)
        self.assertIn("docker login", self.text)
        self.assertIn("--password-stdin", self.text)
        self.assertNotIn("--password ", self.text)
        self.assertNotIn("DOCKER_PASSWORD", self.text)
        self.assertNotIn("GITHUB_ENV", self.text)
        self.assertNotIn('echo "$refresh_token"', self.text)
        self.assertNotIn('echo "$access_token"', self.text)
        self.assertNotIn("curl --verbose", self.text)
        self.assertNotIn("curl -v", self.text)

    def test_build_acr_only_y_plataforma(self):
        self.assertIn("docker build \\", self.publish)
        self.assertIn("docker push", self.publish)
        self.assertIn('DOCKER_BUILDKIT: "1"', self.publish)
        self.assertIn("--file Dockerfile", self.publish)
        self.assertIn("--platform linux/amd64", self.publish)
        self.assertIn('--tag "$image"', self.publish)
        self.assertIn("push_output", self.publish)
        self.assertIn("digest: \\(sha256:", self.publish)
        self.assertIn("RepoDigests", self.publish)
        self.assertIn("ACR_LOGIN_SERVER: acrunihomedev.azurecr.io", self.text)
        self.assertIn("IMAGE_REPOSITORY: unihome-api", self.text)

    def test_tag_unico_y_precheck(self):
        self.assertIn(
            'tag="5255413-gha${WORKFLOW_RUN_ID}-a${WORKFLOW_RUN_ATTEMPT}"',
            self.text)
        self.assertIn("WORKFLOW_RUN_ID: ${{ github.run_id }}", self.text)
        self.assertIn("WORKFLOW_RUN_ATTEMPT: ${{ github.run_attempt }}", self.text)
        self.assertIn("acr_tags()", self.text)
        self.assertIn("/tags/list?n=1000", self.text)
        self.assertIn('grep -Fxq -- "$TAG"', self.text)
        self.assertIn("ya existe", self.text)
        self.assertIn("acr-tags-before.tsv", self.text)
        self.assertIn("acr-tags-after.tsv", self.text)
        self.assertIn("Tags previos intactos", self.text)
        self.assertNotIn("6af478e9", self.text)
        self.assertNotIn("a811b680", self.text)

    def test_snapshot_y_postcheck_de_tags(self):
        self.assertIn("declare -A before_map", self.text)
        self.assertIn("declare -A after_map", self.text)
        self.assertIn("CERTIFIED_DIGEST", self.text)
        self.assertIn("Un tag previo cambió", self.text)
        self.assertIn("Se añadió un tag no autorizado", self.text)
        self.assertIn("El tag nuevo no coincide con el digest certificado", self.text)

    def test_certificacion_de_digest_y_procedencia(self):
        self.assertIn("PUSH_DIGEST", self.text)
        self.assertIn("sha256:[0-9a-f]{64}", self.text)
        self.assertIn("acr_head_digest", self.text)
        self.assertIn("acr_manifest", self.text)
        self.assertIn("acr_blob", self.text)
        self.assertIn("docker-content-digest:", self.text)
        self.assertIn('[ "$PUSH_DIGEST" = "$remote_digest" ]', self.text)
        self.assertIn('[ "$arch" = "amd64" ]', self.text)
        self.assertIn('[ "$os" = "linux" ]', self.text)
        self.assertIn("created_label", self.text)
        self.assertIn(
            '[ "$created_label" = "$BUILD_CREATED" ]', self.text)
        for label in (
            "org.opencontainers.image.source",
            "org.opencontainers.image.revision",
            "org.opencontainers.image.created",
            "org.opencontainers.image.version",
        ):
            self.assertIn(label, self.text)
        self.assertIn("GITHUB_STEP_SUMMARY", self.text)
        self.assertIn("@${DIGEST_VALUE}", self.text)
        self.assertIn("NO CERTIFICADA", self.text)

    def test_concurrencia_sin_cancelacion(self):
        self.assertIn("group: acr-publish-5255413-", self.text)
        self.assertIn("cancel-in-progress: false", self.text)
        self.assertNotIn("cancel-in-progress: true", self.text)

    def test_sin_workflows_reutilizables_ni_artifacts(self):
        uses = re.findall(r"uses:\s*([^\s#]+)", self.text)
        self.assertEqual(set(uses), {CHECKOUT_ACTION, AZURE_LOGIN_ACTION})
        self.assertNotIn("uses: ./.github/workflows/", self.text)
        self.assertNotIn("upload-artifact", self.text)
        self.assertNotIn("download-artifact", self.text)

    def test_no_expone_secretos_en_logs(self):
        self.assertNotRegex(self.text, r"echo[^\n]*secrets\.")
        self.assertNotIn("set -x", self.text)
        self.assertNotIn("printenv", self.text)

    def test_nombre_y_run_name(self):
        self.assertIn(
            "name: UniHome — Publish Backend Image to ACR (Manual Only)",
            self.text)
        self.assertIn("run-name: ACR publish 5255413", self.text)

    def test_yaml_valido_y_solo_dos_jobs(self):
        try:
            import yaml
        except ImportError:
            self.skipTest("PyYAML no disponible")

        document = yaml.safe_load(self.text)
        self.assertIsInstance(document, dict)

        triggers = document.get("on", document.get(True))
        self.assertEqual(set(triggers.keys()), {"workflow_dispatch"})

        inputs = triggers["workflow_dispatch"]["inputs"]
        self.assertEqual(set(inputs.keys()), {"confirm_publish"})
        self.assertTrue(inputs["confirm_publish"]["required"])
        self.assertNotIn("default", inputs["confirm_publish"])

        self.assertEqual(set(document["jobs"].keys()), {"guard", "publish"})


if __name__ == "__main__":
    unittest.main()
