<?php

declare(strict_types=1);

namespace MeOwVERsE\TowerPhp\Presentation\Front;

use MeOwVERsE\TowerPhp\Infrastructure\Http\HttpRequest;

/**
 * The resolver of the display options of a request (MCT-0029, TOWER-6-THEME).
 *
 * The resolver answers two questions at once: which options the page is drawn with, and which
 * cookies the answer has to set.
 *
 * The rule of the boss is that no option cookie is set before the consent:
 *
 * - the visitor did not answer yet: the banner of the consent is shown, and the options of the
 *   query apply to the current view only,
 * - the visitor refused: the cookie of the consent is the only cookie the front sets, and the
 *   options of the query apply to the current view only,
 * - the visitor agreed: the options of the query are written into the cookie of the options, and
 *   the cookie of the options is read on the next page.
 *
 * The session cookie of a signed in user is not a part of this flow: the resolver never touches
 * it.
 */
final class FrontOptionsResolver
{
    /** @var FrontThemes The registry of the themes. */
    private readonly FrontThemes $themes;

    /**
     * @param FrontThemes $themes The registry of the themes.
     */
    public function __construct(FrontThemes $themes)
    {
        $this->themes = $themes;
    }

    /**
     * Resolves the options of a request.
     *
     * @param HttpRequest $request The request.
     *
     * @return FrontResolution The options in charge, the state of the consent and the cookies
     *                          the answer has to set.
     */
    public function resolve(HttpRequest $request): FrontResolution
    {
        $consentCookie = $request->cookie(FrontOptionsCookie::CONSENT_NAME);
        $consent = FrontOptionsCookie::consentState($consentCookie);

        $optionsCookie = $request->cookie(FrontOptionsCookie::OPTIONS_NAME);
        $stored = $consent === FrontOptionsCookie::CONSENT_YES
            ? FrontOptionsCookie::read($optionsCookie, $this->themes)
            : null;
        $options = $stored ?? FrontOptions::defaults();

        $chosen = $this->fromQuery($request, $options);
        $cookies = [];
        $consentAnswer = $this->consentAnswer($request);

        if ($consentAnswer !== null) {
            $cookies[] = FrontOptionsCookie::consent($consentAnswer, $this->isSecure($request));
            if ($consentAnswer === FrontOptionsCookie::CONSENT_ACCEPTED) {
                // The visitor agreed: the options are written into the cookie of the options.
                $cookies[] = FrontOptionsCookie::options($chosen, $this->isSecure($request));
                return new FrontResolution($chosen, FrontOptionsCookie::CONSENT_YES, $cookies);
            }
            if ($optionsCookie !== null && $optionsCookie !== '') {
                // The visitor refused: a cookie of the options of an earlier agreement is
                // cleared, so that it does not come back. When there is none, no cookie of the
                // options is set at all: the cookie of the consent is the only one.
                $cookies[] = FrontOptionsCookie::clearOptions($this->isSecure($request));
            }
            return new FrontResolution($chosen, FrontOptionsCookie::CONSENT_NO, $cookies);
        }

        if ($consent === FrontOptionsCookie::CONSENT_YES) {
            // The visitor agreed before: the options of the query are remembered. The cookie is
            // written only when the options differ from the stored ones, so that an ordinary
            // page view does not carry a cookie of its own.
            if ($stored === null || $stored->toArray() !== $chosen->toArray()) {
                $cookies[] = FrontOptionsCookie::options($chosen, $this->isSecure($request));
            }
            return new FrontResolution($chosen, FrontOptionsCookie::CONSENT_YES, $cookies);
        }

        // No consent yet, or the consent was refused: the options of the query apply to the
        // current view only, and no option cookie is set.
        return new FrontResolution($chosen, $consent, $cookies);
    }

    /**
     * The options the visitor chose in the query, on top of the stored ones.
     *
     * @param HttpRequest $request The request.
     * @param FrontOptions $options The options in charge before the query is read.
     */
    private function fromQuery(HttpRequest $request, FrontOptions $options): FrontOptions
    {
        $slug = $options->theme;
        $step = $options->fontStep;
        $refresh = $options->refresh;

        $chosen = $request->query[FrontOptionsPanel::THEME_PARAMETER] ?? null;
        if (is_string($chosen) && $chosen !== '') {
            $slug = $chosen;
        }

        $font = $request->query[FrontOptionsPanel::FONT_PARAMETER] ?? null;
        if (is_string($font) && $font !== '') {
            if (preg_match('/^[1-5]$/', $font) === 1) {
                $step = (int) $font;
            }
        }

        $interval = $request->query[FrontOptionsPanel::REFRESH_PARAMETER] ?? null;
        if (is_string($interval) && $interval !== '') {
            $refresh = $interval;
        }

        return FrontOptions::make($this->themes, $slug, $step, $refresh);
    }

    /**
     * The answer of the visitor to the banner of the consent, when the request carries one.
     *
     * @param HttpRequest $request The request.
     */
    private function consentAnswer(HttpRequest $request): ?string
    {
        $answer = $request->query[FrontOptionsPanel::CONSENT_PARAMETER] ?? null;
        if (!is_string($answer) || $answer === '') {
            return null;
        }
        if ($answer === FrontOptionsPanel::CONSENT_ACCEPT) {
            return FrontOptionsCookie::CONSENT_ACCEPTED;
        }
        if ($answer === FrontOptionsPanel::CONSENT_DECLINE) {
            return FrontOptionsCookie::CONSENT_DECLINED;
        }
        return null;
    }

    /**
     * Whether the request came in over HTTPS.
     *
     * @param HttpRequest $request The request.
     */
    private function isSecure(HttpRequest $request): bool
    {
        $forwarded = $request->headers['x-forwarded-proto'] ?? '';
        if (is_string($forwarded) && strtolower(trim(explode(',', $forwarded)[0])) === 'https') {
            return true;
        }
        return ($request->headers['https'] ?? '') === 'on';
    }
}
