"""Run after npm run build in client/. Requires Playwright for Python and Chromium."""
from pathlib import Path
from urllib.parse import urlparse

from playwright.sync_api import expect, sync_playwright

DIST = Path(__file__).resolve().parents[1] / "client" / "dist"
URL = "https://builder.test/builder/example"


class Builder:
    def __init__(self, browser):
        self.context = browser.new_context()
        self.context.set_default_timeout(5000)
        self.context.route("**/*", self.respond)
        self.puts = []
        self.mode = "normal"
        self.session = dict(
            id="example", revision=0, checks={}, level="advanced",
            topic=dict(title="Test", taskType="task2", promptText="Prompt",
                       blueprint=[dict(title="Intro", slots=[dict(role="Thesis")])] * 4),
            progress=dict(index=0, stage="sentences", essay="",
                          paragraphs=[dict(sentences=[""], text="") for _ in range(4)]),
        )

    def respond(self, route):
        path = urlparse(route.request.url).path
        if path == "/api/viewer":
            route.fulfill(json=dict(user=dict(onboarded=True, plan="free")))
        elif path == "/api/pages/builder":
            route.fulfill(json=dict(keySource="none", templates=[], sessions=[]))
        elif path == "/api/builder/sessions/example":
            if route.request.method == "PUT":
                change = route.request.post_data_json
                self.puts.append(change)
                if self.mode == "offline":
                    return route.abort()
                assert change["revision"] == self.session["revision"]
                self.session.update(progress=change["progress"], revision=change["revision"] + 1)
                if self.mode == "delay":
                    # The server commits before the tab receives a response.
                    self.delayed = route
                    return
            route.fulfill(json=self.session)
        elif path.startswith("/assets/"):
            route.fulfill(path=DIST / path[1:])
        elif path.startswith("/builder"):
            route.fulfill(path=DIST / "index.html")
        else:
            route.abort()

    def open(self, blocked=False):
        page = self.context.new_page()
        if blocked:
            page.add_init_script("Storage.prototype.setItem = () => { throw new Error('full') }")
        page.goto(URL)
        page.locator("#sentence0").wait_for(timeout=5000)
        return page


def wait_for_draft(page, text):
    page.wait_for_function("""
        text => Object.keys(localStorage).some(key => {
            if (!key.startsWith("escribot:builder:example:")) return false;
            const paragraph = JSON.parse(localStorage.getItem(key)).progress.paragraphs[0];
            return paragraph.sentences[0] === text || paragraph.text === text;
        })
    """, arg=text)


def check(browser):
    app = Builder(browser)
    page, idle = app.open(), app.open()
    sentence = page.locator("#sentence0")
    expect(page.get_by_text("Saved", exact=True)).to_have_count(0)
    top = sentence.bounding_box()["y"]
    sentence.fill("Local writing")
    expect(page.get_by_text("Saving…", exact=True)).to_have_count(0)
    wait_for_draft(page, "Local writing")
    expect(page.get_by_text("Saved on this device", exact=False)).to_have_count(0)
    expect(page.get_by_text("Save now")).to_have_count(0)
    expect(page.get_by_text("Retry save")).to_have_count(0)
    assert sentence.bounding_box()["y"] == top
    idle.close()
    assert page.evaluate("Object.keys(localStorage).some(k => k.startsWith('escribot:builder:'))")
    page.reload()
    expect(page.locator("#sentence0")).to_have_value("Local writing")
    assert not app.puts

    app.mode = "delay"
    page.get_by_text("Weave paragraph →").click()
    page.get_by_label("Woven paragraph").fill("Typed during the PUT")
    wait_for_draft(page, "Typed during the PUT")
    assert len(app.puts) == 1
    page.reload()
    expect(page.get_by_label("Woven paragraph")).to_have_value("Typed during the PUT")
    app.delayed.abort()
    app.mode = "normal"
    with page.expect_response(lambda res: res.request.method == "PUT"):
        page.get_by_text("Edit sentences").click()
    assert app.session["progress"]["paragraphs"][0]["text"] == "Typed during the PUT"
    app.context.close()

    app = Builder(browser)
    first, second = app.open(), app.open()
    first.locator("#sentence0").fill("First tab")
    second.locator("#sentence0").fill("Second tab")
    wait_for_draft(first, "First tab")
    wait_for_draft(second, "Second tab")
    with first.expect_response(lambda res: res.request.method == "PUT"):
        first.get_by_text("Weave paragraph →").click()
    second.reload()
    expect(second.get_by_text("Second tab", exact=True)).to_be_visible()
    app.context.close()

    app = Builder(browser)
    page = app.open()
    app.mode = "offline"
    page.locator("#sentence0").fill("Offline")
    page.get_by_text("Weave paragraph →").click()
    retry = page.get_by_role("button", name="Retry save")
    expect(page.get_by_role("alert")).to_contain_text("Your writing is kept on this device.")
    page.get_by_label("Woven paragraph").fill("Updated offline")
    wait_for_draft(page, "Updated offline")
    retry.click()
    expect(retry).to_be_enabled()
    app.mode = "delay"
    retry.click()
    expect(page.get_by_role("button", name="Retrying…")).to_be_disabled()
    app.delayed.fulfill(json=app.session)
    expect(page.get_by_role("alert")).to_have_count(0)
    expect(retry).to_have_count(0)
    assert app.session["progress"]["paragraphs"][0]["text"] == "Updated offline"
    app.context.close()

    app = Builder(browser)
    page = app.open(blocked=True)
    app.mode = "offline"
    page.locator("#sentence0").fill("Unsaved")
    expect(page.get_by_text("Changes are unsaved.", exact=False)).to_be_visible()
    assert page.evaluate("!dispatchEvent(new Event('beforeunload', {cancelable:true}))")
    page.get_by_text("All topics", exact=False).click()
    expect(page.get_by_text("Leave without saving")).to_be_visible()
    page.get_by_text("Stay", exact=True).click()
    app.mode = "normal"
    with page.expect_response(lambda res: res.request.method == "PUT"):
        page.locator("#sentence0").fill("Back online")
    expect(page.get_by_text("Retry save")).to_have_count(0)
    assert app.session["progress"]["paragraphs"][0]["sentences"] == ["Back online"]
    app.context.close()

    app = Builder(browser)
    page = app.open()
    page.locator("#sentence0").fill("Local copy")
    wait_for_draft(page, "Local copy")
    app.session["revision"] += 1
    app.session["progress"]["paragraphs"][0]["sentences"] = ["Remote copy"]
    page.reload()
    page.get_by_text("Restore local draft").click()
    expect(page.locator("#sentence0")).to_have_value("Local copy")
    page.reload()
    page.get_by_text("Keep server version").click()
    expect(page.locator("#sentence0")).to_have_value("Remote copy")
    assert not app.puts
    page.locator("#sentence0").fill("Leaving")
    with page.expect_response(lambda res: res.request.method == "PUT"):
        page.get_by_text("All topics", exact=False).click()
    assert app.session["progress"]["paragraphs"][0]["sentences"] == ["Leaving"]
    app.context.close()


if __name__ == "__main__":
    with sync_playwright() as playwright:
        check(playwright.chromium.launch())
