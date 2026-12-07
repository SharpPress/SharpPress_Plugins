# DigiShop Test Gateway

A pretend card payment for trying DigiShop's checkout end to end. After placing an order the shopper sees a page with **Pay** and **Decline**; no money moves. The answer is signed, so it can't be faked by editing the address.

It is also the reference for writing a real gateway: see `source/TestGatewayPlugin.cs` and the "Adding a payment gateway" section of DigiShop's readme.

Turn it off on a live shop.
