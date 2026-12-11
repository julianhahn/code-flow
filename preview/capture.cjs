const { createRequire } = require('node:module')
const fs = require('node:fs')
const path = require('node:path')

const [number, route, output, mode] = process.argv.slice(1)
const interactive = mode === 'sign-in'
const appRoute = /^\/app\/[a-z\d_-]+(?:\/[a-z\d_-]+)*$/i
const previewProject = 'plancraft-preview-01'

async function capture() {
    if (!/^\d+$/.test(number) || !appRoute.test(route)) {
        throw new Error('Invalid Plancraft preview page.')
    }
    const origin = `https://pr-${number}.previews.plancraft.dev`
    const target = origin + route
    let chromium
    try {
        const fromPreviewTools = createRequire(path.join(process.cwd(), 'package.json'))
        chromium = fromPreviewTools('playwright').chromium
    } catch {
        throw new Error('Install Playwright in the Code Flow preview folder first. See the preview setup documentation.')
    }
    let context
    try {
        const profile = path.resolve('browser-profile')
        fs.mkdirSync(profile, { recursive: true, mode: 0o700 })
        context = await chromium.launchPersistentContext(profile, {
            headless: !interactive,
            viewport: { width: 1440, height: 900 },
            serviceWorkers: 'block',
            acceptDownloads: false,
        })
    } catch {
        throw new Error('Could not launch the dedicated preview browser. Check the Playwright Chromium installation.')
    }
    try {
        await context.route('**/*', async (requestRoute) => {
            const request = requestRoute.request()
            const url = new URL(request.url())
            const production = /(^|\.)plancraft\.(com|de|app)$/.test(url.hostname)
            const project = url.pathname.match(/\/projects\/([^/]+)/)?.[1]
                ?? url.searchParams.get('database')?.match(/^projects\/([^/]+)/)?.[1]
            const wrongProject = project && /googleapis\.com$/.test(url.hostname) && project !== previewProject
            const offsitePage = request.isNavigationRequest() && url.origin !== origin
            if (production || wrongProject || offsitePage) await requestRoute.abort()
            else await requestRoute.continue()
        })
        const page = context.pages()[0] ?? await context.newPage()
        page.setDefaultTimeout(10_000)
        const response = await page.goto(target, { waitUntil: 'domcontentloaded' })
        if (!response?.ok()) throw new Error('The preview deployment did not serve this page.')
        const signedIn = () => page.waitForURL(url => url.origin === origin && appRoute.test(url.pathname), {
            timeout: interactive ? 40_000 : 6_000,
        })
        // Let the client resolve its saved session before classifying a login redirect.
        await page.locator('body').waitFor({ state: 'visible' })
        await page.waitForTimeout(1000)
        try {
            await signedIn()
        } catch {
            throw new Error('Sign in to the PR preview with your preview test account and try again.')
        }
        if (new URL(page.url()).pathname !== route) {
            const result = await page.goto(target, { waitUntil: 'domcontentloaded' })
            if (!result?.ok()) throw new Error('The preview deployment did not serve this page.')
        }
        await page.waitForTimeout(800)
        if (new URL(page.url()).origin !== origin || new URL(page.url()).pathname !== route) {
            throw new Error('The preview redirected away from this flow’s page.')
        }
        await page.screenshot({ path: output, type: 'png', animations: 'disabled', timeout: 7000 })
    } finally {
        await context.close()
    }
}

capture().catch(error => {
    // Browser errors can contain logged URLs or application data.
    const expected = /^(Invalid Plancraft|Install Playwright|Could not launch|The preview|Sign in to the PR)/
    process.stderr.write(expected.test(error.message) ? error.message : 'Could not capture the preview page.')
    process.exitCode = 1
})
