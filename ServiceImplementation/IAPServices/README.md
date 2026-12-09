# IAP (Unity IAP 5)

`3rd.IAP` sells store products through Unity IAP 5: it starts the store, buys, checks receipts, and hands every valid order to a fulfiller that grants it **exactly once** before the order is confirmed.

What an order pays, the ledger of granted orders and the side effects live in the GDK Transactions module: see "IAP fulfillment" in `com.gdk.core/Meta/GameBusiness/Transactions/README.md`.

## Start here

1. Open **GDK Manager > Economy > IAP**. The page installs the Unity IAP package (`com.unity.purchasing`, the version of `IapConfig`), takes the Google Play licence key, and lists the products of the product blueprint.
2. Tick **IAP** (and **IAP fulfillment**) in **GDK Manager > Economy**. `EconomyInstaller` calls `IapInstaller`; a game does not call it itself.
3. To check receipts with your own keys (Unity's obfuscated tangles), bind `UnityIapReceiptValidationKeys` before `EconomyInstaller`. Without it the key of the IAP page is used.

## Pieces

| Piece | Role |
|---|---|
| `IIapServices` | The store for the game: `Initialize`, `PurchaseProduct`, `FindProduct`, `FetchProduct`, prices, `IsProductAvailable`, `OnPurchaseFlow`. Inject it; never use `StoreController` outside this module. |
| `UnityIAPHandler` | The Unity IAP implementation (`UNITY_IAP` defined). Store events go to the order processor; it fetches unfinished purchases after the products, and retries parked orders (5 s to 300 s, on focus, and when the fulfiller is ready). |
| `DummyIapServices` | Without Unity IAP (no `UNITY_IAP`) or without the IAP module: purchases complete at once and every product is available. Sells nothing for real. |
| `IapOrderProcessor` | Pure C#: validate, check the fulfiller, fulfil, confirm. Parks and retries an order whose validation is retryable, whose fulfiller is not ready or asks to retry, or whose confirmation failed. |
| `IIapPurchaseFulfiller` | Optional hook the handler calls for every valid order. The GDK `IapFulfillmentInstaller` binds it. |
| `IapReceiptValidationService` | Runs the available `IIapReceiptValidator`s by `Priority`. `RetryableFailure` or an exception falls back to the next one; `Invalid` is final. |
| `UnityCrossPlatformReceiptValidator` | Android: the Google signature, with `UnityIapReceiptValidationKeys`. iOS 15+: StoreKit 2 transactions are verified on the device, so it returns valid. |
| `IIapOrderObserver` | Told once per transaction per session, before validation. Never decides delivery (analytics hand-over, for example). |
| `IapConfig` | Package version, Google Play licence key, product blueprint, product sync workflow, ticked setup steps. Edited on the IAP page. |
| `IapInstaller` | Binds the keys (unless bound), every `IIapReceiptValidator` and `IIapOrderObserver` class in the loaded assemblies, the validation service, and the handler (or the dummy without `UNITY_IAP`). |

## Order flow

```
Store → OnPurchasePending → IapOrderProcessor
  → first time this session: IIapOrderObserver.OnOrderReceived
  → validate (Invalid: never confirmed | Retryable: parked, retried)
  → fulfiller.IsFulfilled(transaction)? (granted and saved) → confirm only
  → fulfiller.FulfillAsync → Granted → ConfirmPurchase
                           → RetryLater → parked, not confirmed, retried
```

- Every valid order is granted once, then confirmed. Unity IAP gives an unconfirmed order again only once per session (Google: when purchases are fetched; Apple: `Transaction.updates` at launch). An unconfirmed Google order stays owned: buying the product again fails with `DuplicateTransaction`, and Google refunds it after 3 days.
- `isUserInitiated` is captured before any await: an order delivered after a restart is not a purchase the player is waiting for.

## Errors

| Case | Exception for the buyer | Then |
|---|---|---|
| Product not found | `IAPPurchaseFailedException` | |
| Receipt invalid | `IAPPurchaseFailedException` | Not confirmed |
| Validation or fulfilment pending | `IAPPurchasePendingFulfillmentException` | Granted later by itself |
| Payment pending (deferred, slow card) | `IAPPurchaseDeferredException` | Granted when the payment completes |
| An earlier purchase of the product is unfinished | `IAPDuplicatePurchaseException` | The handler fetches purchases, so the old order is granted and consumed |
| Confirmation failed | | Retried, at most 10 times a session; the ledger prevents a second grant next session |

The game turns each exception into its own message.

## Analytics

- `IIapServices.OnPurchaseFlow` reports each step of a purchase: `click`, `store_success`, `store_fail`, `cancel`, `pending`, `validate_fail`, `delivered`, `redelivered`, `deliver_fail`, `confirm_fail`. Retries do not repeat `store_success`, nor `pending` with the same reason. `is_delayed` is fixed when the order is first seen in the session. On Android the transaction id is the `GPA.*` order id from the receipt. A paid order that was never delivered has `store_success` and no `delivered` or `redelivered`.
- The analytics module (`AnalyticServiceHandler`) listens to `StoreController.OnPurchaseConfirmed` for revenue events and to `OnPurchaseFlow` for the `iap_flow` event.

## AppsFlyer

- AppsFlyer must never decide delivery. Until 2026-11 its validator was the only one used. Its iOS callback often never came, so 35 to 40% of paid iOS orders stayed parked: never delivered, never confirmed. `AppsflyerPurchaseConnectorReceiptValidator` is kept off (`IsEnabled = false`).
- AppsFlyer revenue does not depend on a validator. With StoreKit 2, consumables are logged by AppsFlyer itself only on iOS 18+ with `SKIncludeConsumableInAppPurchaseHistory = YES`:
  - `AppsflyerConsumableHistoryPostProcessor` (`UNITY_IOS && APPSFLYER`) sets that flag in Info.plist.
  - `AppsflyerConsumableLogger`, an `IIapOrderObserver`, logs consumables on iOS 15 to 17 only, so iOS 18+ is not counted twice.

## Rules

| Rule | Why |
|---|---|
| Grant rewards and side effects in the fulfiller (Transactions: catalog and `IIapProductFulfilledHandler`), never in a purchase callback of the UI. | Delayed orders have no UI callback. |
| Never leave a valid order unconfirmed. | Google keeps the product owned and refunds it. |
| Test fakes of `IIapReceiptValidator` or `IIapOrderObserver` are `DispatchProxy` instances or lambdas, not classes. | `IapInstaller` binds every such class in the loaded assemblies, test assemblies included in the Editor. |
| Product ids come from the product blueprint, never from code. | One list for the stores, the sync workflow and the game. |

There is no server validation: a modded client that fakes the whole purchase is not stopped by a check on the device.

## Device checks

| Check | Expected |
|---|---|
| Normal purchase (Android, iOS) | Reward once, `Purchase completed` in the log |
| Kill the app after paying, reopen | `Pending Product` in the log, reward, order consumed |
| Google "slow test card" | Pending message; reward when the payment completes |
| Unfinished old order, buy the same product | `DuplicateTransaction`, old order granted and consumed, buying again works |
| Modded or fake receipt | `rejected by ...` in the log, no reward, not confirmed |
| Purchase cancelled | `Purchase Failed ... UserCancelled` |

Log keywords for support: `[Unity IAP] Pending Product`, `already fulfilled, confirming`, `will be retried`, `Purchase confirmation failed`, `No pending purchase request and no fulfiller`.
