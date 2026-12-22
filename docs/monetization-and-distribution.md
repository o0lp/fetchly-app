# Monetization and distribution notes

These are product recommendations to revisit as Fetchly grows, not legal or tax advice. Checked 2026-12-22.

## Repository and licence

- Keeping the repository public is compatible with charging for commercial use under the current dual-licence model. Public source improves discovery and trust; private visibility is only needed if the product should no longer distribute source under those terms.
- The current [licence](../LICENSE.md) offers PolyForm Small Business and PolyForm Noncommercial. The latter permits use by educational institutions, charities, public research, public safety/health organizations, environmental protection organizations and government institutions regardless of size or funding. This means some large organizations can use Fetchly without a commercial licence.
- Get qualified legal advice before relying on or changing these terms. Make the intended free/paid categories precise, especially treatment of schools, charities, government, contractors, subsidiaries and affiliates. Rights already granted under published terms may continue after a future licence change.
- A licence agreement is the primary boundary; a client-side key cannot prevent someone from patching a desktop app.

## One-time commercial purchases and keys

- Prefer a clearly defined one-time commercial licence over a subscription if that fits the product: specify users/devices, perpetual use versus update term, major-version upgrades, and how reactivation/device replacement works.
- A merchant of record such as Lemon Squeezy can collect payment, handle applicable transaction taxes, deliver a product and issue keys. Its published base fee is 5% + $0.50 per transaction, with possible additional fees. Reconfirm current pricing and eligibility before launch.
- Lemon Squeezy's License API supports activation, validation and deactivation. Keep any store/API secret on a trusted server, never in the app. Do not make routine app startup depend on a live licence server; provide an offline grace path.
- For fully offline validation, issue a signed licence payload and embed only the public verification key in the app. Keep the signing private key on a controlled server. Avoid tying licences to brittle hardware identifiers.
- Consider keeping the basic tester broadly usable and charging for commercial entitlements such as managed seats, shared team workspaces or enterprise integrations. Make donation explicitly separate from purchase and licence entitlement.

## Hosting and downloads

- Use `Fetchly.o0lp.com` as a small static product/download page; a new paid server is not necessary for the first release. The domain registration still has its normal renewal cost.
- Host installers as versioned GitHub Release assets, not in the git repository. GitHub documents a 2 GiB per-asset limit and no release bandwidth limit.
- Cloudflare Pages can host a static site on a custom domain, but each Pages asset is limited to 25 MiB. Link larger installers to GitHub Releases. Cloudflare R2 is an alternative for larger files or controlled download URLs; its current free tier includes 10 GB-month storage and free egress, with operation limits. Check provider pricing and terms before launch.
- Publish SHA-256 checksums and sign Windows installers. Signing helps establish publisher identity and reduce installation friction, but certificate pricing and reputation requirements need separate evaluation.

## Optional support

- Provide a visible but non-blocking **Support Fetchly** link that opens the GitHub Sponsors page in the user's browser. GitHub Sponsors supports one-time sponsorship; it says personal-account sponsorships have no platform fee, while organization sponsorship fees may apply.
- Donations should never be required to use free tiers or be mistaken for a commercial licence. Keep support optional and make the payment destination transparent.

## References

- [PolyForm Small Business License](https://polyformproject.org/licenses/small-business/1.0.0/)
- [PolyForm Noncommercial License](https://polyformproject.org/licenses/noncommercial/1.0.0/)
- [Lemon Squeezy pricing](https://www.lemonsqueezy.com/pricing)
- [Lemon Squeezy licence-key guide](https://docs.lemonsqueezy.com/guides/tutorials/license-keys)
- [GitHub Releases](https://docs.github.com/en/repositories/releasing-projects-on-github/about-releases)
- [Cloudflare Pages limits](https://developers.cloudflare.com/pages/platform/limits/)
- [Cloudflare R2 pricing](https://developers.cloudflare.com/r2/pricing/)
- [GitHub Sponsors](https://docs.github.com/sponsors/getting-started-with-github-sponsors/about-github-sponsors)
