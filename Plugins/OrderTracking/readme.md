# Order Tracking

Add a carrier and a tracking code to DigiShop orders. The customer sees them on the order page and by email.

## Use

1. Install DigiShop 2.9.6 or newer, then this plugin.
2. Open an order under **Orders**. In **Shipment tracking**, pick or type the carrier, enter the code and save.

**Mark the order as shipped** and **Email the code to the customer** are ticked for you. When both apply, the code goes into the shop's "shipped" email, so the customer gets one message and not two. If that email is turned off in the shop's settings, a separate one is sent.

An order can have several codes, for example when it is sent in two boxes.

## Carriers

Iran Post, Tipax, Mahex, DHL, UPS, FedEx and USPS are built in. Most links open the shipment directly. For Tipax and Mahex the link opens their tracking page, where the customer enters the code.

To use your own list, enter one carrier per line in the plugin's settings:

```
My Courier | https://example.com/track?id={code}
Local Bike
```

The address is optional. You can also type any other carrier's name on an order, and it is saved without a link.
