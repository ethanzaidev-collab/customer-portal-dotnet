"""Records the demo: drives the real portal in Chrome and saves every frame the browser paints, with timings.

    tools/demo/record.sh var/takes/take1

Nothing is staged: the script clicks and types as a person would, and each person has a browser window of their own. Two things
are added to the picture, the caption bar and a pointer at the place of the mouse, which a recorded browser does not show.
tools/demo/build.py shortens the waits for the ERP.
"""

import asyncio
import base64
import json
import os
import sys
import time
import urllib.request
from pathlib import Path

from playwright.async_api import Locator, Page, async_playwright, expect

PORTAL = f"http://localhost:{os.environ['PORTAL_PORT']}"
ERP = f"http://localhost:{os.environ['ERP_PORT']}/stand-in"
OUT = Path(sys.argv[1])
(OUT / "frames").mkdir(parents=True, exist_ok=True)
frames, marks = [], []

STYLE = """
html{overflow-x:hidden}
body{padding-top:56px !important}
#demo-caption{position:fixed;top:0;left:0;right:0;height:56px;display:flex;align-items:center;gap:20px;background:#fff;color:#17262e;
  font:450 18px/1.3 'Archivo Variable',Arial,sans-serif;z-index:1000000;padding:0 28px;border-bottom:3px solid #b0341a}
#demo-caption b{font-weight:680}
#demo-caption i{font-style:normal;background:#b0341a;color:#fff;font-weight:640;padding:3px 11px;font-size:16px;white-space:nowrap}
#demo-pointer{position:fixed;left:0;top:0;width:22px;height:28px;z-index:1000002;pointer-events:none;transform:translate(1200px,700px);
  filter:drop-shadow(0 1px 2px rgba(0,0,0,.5))}
#demo-pointer.down{scale:.82}
#demo-card{position:fixed;inset:0;background:#17262e;color:#dfe6ea;z-index:1000001;display:flex;flex-direction:column;justify-content:center;
  padding:0 130px;font-family:'Archivo Variable',Arial,sans-serif;opacity:0;transition:opacity .5s}
#demo-card h1{font-size:50px;margin:0 0 10px;font-weight:660;color:#fff}
#demo-card p{margin:0}
#demo-card p.lead{font-size:22px;margin-bottom:28px}
#demo-card ul{list-style:none;margin:0 0 28px;padding:0;border-top:3px solid #a9b7bf}
#demo-card li{font-size:20px;padding:12px 0;border-bottom:1px solid #3d5059}
#demo-card li b{color:#fff;font-weight:680}
#demo-card p.link{font-weight:660;font-size:22px;color:#fff}
#demo-card p.small{font-size:16px;margin-top:14px;line-height:1.5;max-width:1150px}
"""

DRESS = """() => {
  if (document.getElementById('demo-caption')) return;
  const bar = document.createElement('div'); bar.id = 'demo-caption'; document.body.appendChild(bar);
  const p = document.createElement('div'); p.id = 'demo-pointer';
  p.innerHTML = '<svg viewBox="0 0 22 28" width="22" height="28"><path d="M2 2v20l5-5 3.500 8 3.500-1.500-3.500-8h7z" fill="#17262e" stroke="#fff" stroke-width="1.600"/></svg>';
  document.body.appendChild(p);
  addEventListener('mousemove', (e) => { p.style.transform = `translate(${e.clientX - 2}px,${e.clientY - 2}px)` }, true);
  addEventListener('mousedown', () => p.classList.add('down'), true);
  addEventListener('mouseup', () => setTimeout(() => p.classList.remove('down'), 120), true);
}"""


def erp(path: str) -> None:
    urllib.request.urlopen(urllib.request.Request(f"{ERP}{path}", method="POST")).read()


async def main() -> None:
    async with async_playwright() as p:
        browser = await p.chromium.launch(
            channel="chrome",
            headless=True,
            args=["--hide-scrollbars", "--force-color-profile=srgb", "--force-device-scale-factor=1.25", "--window-size=1536,951"],
        )
        expect.set_options(timeout=25_000)
        current: dict = {"cdp": None}
        said = {"who": ""}

        async def window(name: str, path: str) -> Page:
            context = await browser.new_context(no_viewport=True, locale="en-GB", timezone_id="Europe/Berlin", bypass_csp=True)
            page = await context.new_page()
            page.set_default_timeout(25_000)
            await page.goto(PORTAL)
            await page.get_by_role("button", name=name).click()
            await page.get_by_role("button", name="Sign out").wait_for()
            await page.goto(PORTAL + path)
            await page.locator("h1, [role=alert]").first.wait_for()
            await page.add_style_tag(content=STYLE)
            await page.evaluate(DRESS)
            await page.evaluate("() => document.fonts.ready")
            await page.wait_for_timeout(700)
            return page

        async def film(page: Page) -> None:
            """The camera goes to this window."""
            if current["cdp"]:
                await current["cdp"].send("Page.stopScreencast")
                await asyncio.sleep(0.15)
            await page.bring_to_front()
            cdp = await page.context.new_cdp_session(page)
            current["cdp"], current["page"] = cdp, page

            async def on_frame(event: dict) -> None:
                if current["cdp"] is cdp:
                    name = f"{len(frames):06d}.jpg"
                    frames.append({"file": name, "t": time.time()})
                    (OUT / "frames" / name).write_bytes(base64.b64decode(event["data"]))
                try:
                    await cdp.send("Page.screencastFrameAck", {"sessionId": event["sessionId"]})
                except Exception:
                    pass

            cdp.on("Page.screencastFrame", lambda e: asyncio.ensure_future(on_frame(e)))
            await cdp.send("Page.startScreencast", {"format": "jpeg", "quality": 92, "maxWidth": 2000, "maxHeight": 1200, "everyNthFrame": 1})

        async def write(page: Page, who: str, text: str) -> None:
            await page.evaluate(
                "([who, text]) => { document.getElementById('demo-caption').innerHTML = (who ? '<i>' + who + '</i>' : '') + '<span>' + text + '</span>'; }",
                [who, text],
            )
            # On a page that stands still this is a single repaint, and the screencast can miss it. A few more make sure.
            for _ in range(4):
                await page.wait_for_timeout(40)
                await page.evaluate("() => { const c = document.getElementById('demo-caption'); c.style.outline = c.style.outline ? '' : '1px solid #fff'; }")

        async def caption(text: str) -> None:
            await write(current["page"], said["who"], text)
            await pause(0.2)

        async def to(page: Page, who: str, text: str) -> None:
            await write(page, who, text)
            said["who"] = who
            await film(page)

        async def pause(seconds: float) -> None:
            await current["page"].wait_for_timeout(int(seconds * 1000))

        async def point(target: Locator) -> None:
            await target.scroll_into_view_if_needed()
            box = await target.bounding_box()
            assert box
            await current["page"].mouse.move(box["x"] + min(box["width"] / 2, 90), box["y"] + box["height"] / 2, steps=24)
            await pause(0.25)

        async def click(target: Locator) -> None:
            await point(target)
            await current["page"].mouse.down()
            await pause(0.08)
            await current["page"].mouse.up()

        async def type_into(target: Locator, text: str) -> None:
            await click(target)
            await target.press_sequentially(text, delay=28)

        async def scroll(to_y: int) -> None:
            await current["page"].evaluate("(y) => window.scrollTo({ top: y, behavior: 'smooth' })", to_y)
            await pause(0.9)

        async def waiting(what: str, target: Locator, seconds: int) -> None:
            started = time.time()
            await expect(target).to_be_visible(timeout=seconds * 1000)
            marks.append({"from": started + 0.5, "to": time.time() - 0.3, "what": what})

        # 1. A customer and the orders
        anna = await window("Anna Reuter", "/orders")
        await to(anna, "", "<b>Customer portal</b> in C#/.NET, PostgreSQL and Vue. Orders come from an ERP over OData")
        await pause(3.4)
        said["who"] = "Anna, customer"
        await caption("Every order is a carriage on a rail. The black mark is the day she asked for, <b>red is how much later it will be</b>.")
        await pause(5.2)

        # 2. The ERP moves a date
        await click(anna.get_by_role("link", name="12400105"))
        await anna.get_by_role("heading", name="Order 12400105").wait_for()
        await caption("This order is on time: asked for 9 January, confirmed for 9 January.")
        await pause(3.0)
        await caption("Now the date moves in the ERP. <b>The open page follows by itself.</b>")
        await pause(0.6)
        erp("/orders/12400105/delay/6")
        await waiting("the next reading of the ERP", anna.get_by_text("6 days later than you asked").first, 60)
        await pause(2.4)
        await scroll(400)
        await caption("What changed is listed, <b>once per change</b>, even if the ERP sends it again or in the wrong order.")
        await pause(4.4)

        # 3. The ERP goes away
        await scroll(0)
        await click(anna.get_by_role("link", name="All orders"))
        await anna.get_by_role("heading", name="Orders").wait_for()
        await caption("Now the ERP is switched off. <b>After a minute without news, the page says so.</b>")
        await pause(2.4)
        erp("/mode/down")
        await waiting("until the data counts as old", anna.get_by_text("Our order system is not answering"), 120)
        await pause(0.5)
        await caption("<b>The orders stay, with the time they are from.</b> Pages read a copy in PostgreSQL and never wait for the ERP.")
        await pause(5.4)
        ines = await window("Ines Falk", "/support/erp")
        await expect(ines.get_by_text("cannot be read since")).to_be_visible()
        await to(ines, "Ines, support", "Support sees since when the ERP cannot be read, and why.")
        await pause(3.6)

        # 4. A report while the ERP is away, and an answer that gets lost
        await to(anna, "Anna, customer", "Reporting a problem works without the ERP.")
        await click(anna.get_by_role("link", name="Requests"))
        await click(anna.get_by_role("link", name="Report a problem"))
        await anna.get_by_label("What kind").wait_for()
        await type_into(anna.get_by_label("Order number"), "12400105")
        await point(anna.get_by_label("What kind"))
        await anna.get_by_label("What kind").select_option("lateDelivery")
        await type_into(anna.get_by_label("In one line"), "We need the profile rails first")
        await type_into(anna.get_by_label("What happened?"), "Could you send item 20 ahead of the rest?")

        async def lose_the_answer(route) -> None:
            await route.fetch()
            await route.abort()

        await anna.route("**/api/requests", lose_the_answer, times=1)
        await caption("She sends it. The portal gets it, but for this recording <b>the answer is thrown away on its way back</b>.")
        await pause(1.6)
        send = anna.get_by_role("button", name="Send to support")
        await click(send)
        await anna.get_by_text("It is safe to send the same thing twice").wait_for()
        await pause(3.0)
        await caption("Was it sent or not? She presses again.")
        await pause(0.8)
        await click(send)
        await anna.get_by_role("heading", name="We need the profile rails first").wait_for()
        await pause(0.8)
        await click(anna.get_by_role("link", name="All requests"))
        await expect(anna.get_by_role("link", name="We need the profile rails first")).to_have_count(1)
        await caption("<b>One request, not two.</b> In the tests, forty sends at the same moment also gave one.")
        await point(anna.get_by_role("link", name="We need the profile rails first"))
        await pause(3.8)

        # 5. The ERP comes back
        await click(anna.get_by_role("link", name="Orders", exact=True))
        await anna.get_by_text("Our order system is not answering").wait_for()
        await caption("The ERP is switched on again. <b>Nobody has to do anything.</b>")
        await pause(1.0)
        erp("/mode/normal")
        await waiting("the next reading of the ERP", anna.get_by_text("Order data from today"), 60)
        await pause(2.6)

        # 6. Another company
        marco = await window("Marco Vieri", "/orders/12400105")
        await expect(marco.get_by_role("alert")).to_have_text("There is no such order in your account")
        await to(marco, "Marco, another company", "He opens the address of Anna's order, /orders/12400105. <b>The same answer as for an order that does not exist.</b>")
        await pause(5.0)

        # 7. Two colleagues, one request
        ines = await window("Ines Falk", "/support")
        await to(ines, "Ines, support", "Anna's request is in the queue. <b>Ines and her colleague Jonas both open it.</b>")
        await pause(2.6)
        await click(ines.get_by_role("link", name="We need the profile rails first"))
        await ines.get_by_label("Status").wait_for()
        jonas = await window("Jonas Wirth", ines.url.removeprefix(PORTAL))
        await jonas.get_by_label("Status").wait_for()
        await ines.get_by_label("Status").select_option("inProgress")
        await ines.get_by_label("Assigned to").select_option(label="Ines Falk (you)")
        await caption("Ines takes it and answers.")
        await type_into(ines.get_by_label("Message to the customer"), "Yes. Item 20 can leave this week.")
        await click(ines.get_by_role("button", name="Save and send to customer"))
        await ines.get_by_text("Saved.").wait_for()
        await pause(1.4)

        await to(jonas, "Jonas, support", "Jonas still sees the old state, and writes the opposite.")
        await pause(1.0)
        await jonas.get_by_label("Status").select_option("waiting")
        await type_into(jonas.get_by_label("Message to the customer"), "Sorry, we can only ship complete.")
        await click(jonas.get_by_role("button", name="Save and send to customer"))
        await jonas.get_by_role("heading", name="This request changed while you had it open").wait_for()
        await caption("<b>He is told what changed and by whom. Nothing was sent.</b> His text is still there, and he decides.")
        await pause(6.4)
        await click(jonas.get_by_role("button", name="Take the current state, keep my text"))
        await pause(0.8)
        await caption("He takes over her state and turns his text into a note that <b>the customer never sees</b>.")
        text = jonas.get_by_label("Message to the customer")
        await click(text)
        await text.press("Control+a")
        await text.press_sequentially("I would have shipped complete. Please check freight costs.", delay=22)
        await click(jonas.get_by_label("Keep this text inside support"))
        await pause(0.4)
        await click(jonas.get_by_role("button", name="Save", exact=True))
        await jonas.get_by_text("Saved.").wait_for()
        await pause(3.4)

        # 8. The end card
        await jonas.evaluate(
            """() => { document.getElementById('demo-pointer').remove();
              const d = document.createElement('div'); d.id = 'demo-card';
              d.innerHTML = `<h1>Customer portal</h1>
                <p class="lead">Opens while the ERP is down. Keeps companies apart. Tells people when they are about to overwrite each other.</p>
                <ul><li><b>Two locks</b> between companies: in every query, and again in PostgreSQL. Each is tested with the other one taken away</li>
                    <li><b>152 automated tests</b>, in .NET, TypeScript and real Chrome</li>
                    <li><b>69 rules broken on purpose</b>, one at a time: the tests noticed all of them</li>
                    <li>ASP.NET Core 10, EF Core, PostgreSQL, TypeScript, Vue, OData V2</li></ul>
                <p class="link">github.com/ethanzaidev-collab/customer-portal-dotnet</p>
                <p class="small">A personal demo on synthetic data; people and companies are invented. The ERP is a stand-in written for it: this has never been
                  connected to a real SAP system. Recorded live, no AI in it. Three waits for the ERP are shortened.</p>`;
              document.body.appendChild(d); requestAnimationFrame(() => d.style.opacity = 1); }"""
        )
        await pause(7.5)
        await current["cdp"].send("Page.stopScreencast")
        await asyncio.sleep(0.4)
        frames.append({"file": frames[-1]["file"], "t": time.time()})  # holds the last picture until the end
        (OUT / "frames.json").write_text(json.dumps({"frames": frames, "marks": marks}, indent=1))
        await browser.close()
    print(len(frames), "frames,", round(frames[-1]["t"] - frames[0]["t"], 1), "s; waits:", [(m["what"], round(m["to"] - m["from"], 1)) for m in marks])


asyncio.run(main())
