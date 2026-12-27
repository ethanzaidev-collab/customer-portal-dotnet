#!/usr/bin/env python3
"""Measures what customers feel while the ERP is in trouble. Needs the running demo; leaves the ERP in normal mode.

    python3 tools/measure.py
"""
import http.cookiejar
import json
import statistics
import time
import urllib.request

PORTAL, ERP = "http://localhost:8350", "http://localhost:8351/stand-in/mode/"
opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))


def portal(path, body=None):
    data = None if body is None else json.dumps(body).encode()
    request = urllib.request.Request(PORTAL + path, data, {"X-Portal": "1", "Content-Type": "application/json"})
    return json.load(opener.open(request, timeout=30))


def mode(name):
    urllib.request.urlopen(urllib.request.Request(ERP + name, method="POST")).read()


def load(count=300):
    times = []
    for _ in range(count):
        start = time.perf_counter()
        portal("/api/orders?show=all")
        times.append((time.perf_counter() - start) * 1000)
    return f"median {statistics.median(times):5.1f} ms, 95th percentile {statistics.quantiles(times, n=20)[18]:5.1f} ms, slowest {max(times):5.1f} ms"


portal("/api/session", {"email": "anna.reuter@brennholt.example", "password": "demo-only"})
load(50)  # warm up
try:
    for name in ["normal", "slow", "error", "down", "cut", "webpage"]:
        mode(name)
        time.sleep(1)
        print(f"ERP {name:8} order list: {load()}")
    mode("normal")
    time.sleep(20)  # at least one complete run, or the count below starts too late
    mode("down")
    start = time.time()
    while portal("/api/orders")["freshness"]["current"]:
        time.sleep(0.5)
    print(f"ERP down: customers are told after {time.time() - start:.0f} s")
    mode("normal")
    start = time.time()
    while not portal("/api/orders")["freshness"]["current"]:
        time.sleep(0.5)
    print(f"ERP back: data is current again after {time.time() - start:.0f} s")
finally:
    mode("normal")
