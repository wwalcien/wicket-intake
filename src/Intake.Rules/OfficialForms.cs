namespace Intake.Rules;

public static class OfficialForms
{
    public static bool HasBlank(string? code) =>
        code is Imm5476.Code or Imm5645.Code or Imm5707.Code or Imm5257.Code or Imm1294.Code or Imm5669.Code;
}
